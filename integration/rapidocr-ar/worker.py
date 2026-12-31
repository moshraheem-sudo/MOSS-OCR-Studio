"""Persistent CPU-only bridge to RapidOCR with pinned local Arabic ONNX models.

Reads one JSON request per line from stdin and writes one JSON response per line.
The model files and RapidOCR package are local; no download or network access happens.

Word-spacing reconstruction (reproducible defect fix):
The pinned Arabic PP-OCRv3 recognition model emits correct letters but almost never
emits the space token (measured: CER 12.54%, WER 100% on the reference Arabic page).
Pure English lines are unaffected. To fix text reconstruction without touching the
model weights or the recognizer, the worker:
  1. keeps the recognizer's raw left-to-right spatial character stream,
  2. locates true word gaps from blank column runs in the original line image
     (word gaps are >= 0.16 x line height; intra-word gaps are <= 0.11 x line height),
  3. maps each gap to the nearest character boundary using the CTC time-step
     alignment already produced by the recognizer,
  4. applies the same python-bidi display reordering RapidOCR used before.
No words or characters are invented, changed, or removed; only spaces are restored.
"""

import json
import os
import sys
import time
import traceback

if hasattr(sys.stdin, "reconfigure"):
    sys.stdin.reconfigure(encoding="utf-8", errors="replace")
if hasattr(sys.stdout, "reconfigure"):
    sys.stdout.reconfigure(encoding="utf-8", errors="strict")
if hasattr(sys.stderr, "reconfigure"):
    sys.stderr.reconfigure(encoding="utf-8", errors="replace")

os.environ.setdefault("OMP_NUM_THREADS", "2")
os.environ.setdefault("MKL_NUM_THREADS", "2")
os.environ.setdefault("ORT_DISABLE_TELEMETRY", "1")

_model_dir = None
_engine = None
_hooks_installed = False
_probe = {"batches": [], "img_sizes": [], "enabled": False}

WORD_GAP_HEIGHT_FRACTION = 0.16


def send(payload):
    sys.stdout.write(json.dumps(payload, ensure_ascii=False) + "\n")
    sys.stdout.flush()


def install_hooks():
    """Capture per-character CTC timing and crop sizes without changing the package."""
    global _hooks_installed
    if _hooks_installed:
        return
    import rapidocr.ch_ppocr_rec.main as recmain
    from rapidocr.ch_ppocr_rec.main import TextRecognizer
    from rapidocr.ch_ppocr_rec.utils import CTCLabelDecode

    # The worker performs the same bidi reordering itself after space restoration.
    recmain.reorder_bidi_for_display = lambda texts: tuple(texts)

    original_pp = CTCLabelDecode.__call__

    def probe_pp(self, preds, return_word_box=False, **kw):
        if _probe["enabled"]:
            try:
                idx, _prob = preds
                chars = self.character
                rows = idx.tolist()
                entries = []
                for row in rows:
                    toks = []
                    prev = None
                    for t, r in enumerate(row):
                        if r != 0 and r != prev:
                            toks.append((t, chars[r]))
                        prev = r
                    entries.append(toks)
                _probe["batches"].append({
                    "rows": entries,
                    "T": len(rows[0]) if rows else 0,
                    "wrs": [float(x) for x in kw.get("wh_ratio_list", [])],
                    "max_wh": float(kw.get("max_wh_ratio", 1.0) or 1.0),
                })
            except Exception:
                _probe["batches"] = []
        return original_pp(self, preds, return_word_box, **kw)

    CTCLabelDecode.__call__ = probe_pp

    original_call = TextRecognizer.__call__

    def probe_call(self, args):
        if _probe["enabled"]:
            try:
                import numpy as np
                img_list = [args.img] if isinstance(args.img, np.ndarray) else args.img
                _probe["img_sizes"] = [(int(im.shape[1]), int(im.shape[0])) for im in img_list]
            except Exception:
                _probe["img_sizes"] = []
        return original_call(self, args)

    TextRecognizer.__call__ = probe_call
    _hooks_installed = True


def build_engine(model_dir, use_cls=False, lang="arabic", engine_type="onnxruntime"):
    from rapidocr import EngineType, RapidOCR

    install_hooks()
    engine_map = {
        "onnxruntime": EngineType.ONNXRUNTIME,
        "openvino": getattr(EngineType, "OPENVINO", EngineType.ONNXRUNTIME),
        "paddle": getattr(EngineType, "PADDLE", EngineType.ONNXRUNTIME),
        "torch": getattr(EngineType, "TORCH", EngineType.ONNXRUNTIME),
    }
    selected_engine = engine_map.get(str(engine_type).lower(), EngineType.ONNXRUNTIME)
    params = {
        "Global.use_cls": bool(use_cls),
        "Det.engine_type": selected_engine,
        "Det.model_path": str(model_dir / "detection/v3/det.onnx"),
        "Rec.engine_type": selected_engine,
        "Rec.lang_type": lang,
        "Rec.model_path": str(model_dir / "languages/arabic/rec.onnx"),
        "Rec.rec_keys_path": str(model_dir / "languages/arabic/dict.txt"),
    }
    return RapidOCR(params=params)


def _line_gaps(gray, box, height_fraction=WORD_GAP_HEIGHT_FRACTION):
    """True word gaps (blank column runs wider than height_fraction x line height)."""
    import numpy as np

    height_img, width_img = gray.shape
    x0 = max(0, int(np.floor(box[0])))
    y0 = max(0, int(np.floor(box[1])))
    x1 = min(width_img, int(np.ceil(box[2])))
    y1 = min(height_img, int(np.ceil(box[3])))
    if x1 - x0 < 4 or y1 - y0 < 4:
        return [], (x0, y0, x1, y1)
    crop = gray[y0:y1, x0:x1]
    low, high = int(crop.min()), int(crop.max())
    if high - low < 40:
        return [], (x0, y0, x1, y1)
    threshold = low + 0.5 * (high - low)
    columns_with_ink = (crop < threshold).any(axis=0)
    ink_columns = np.where(columns_with_ink)[0]
    if len(ink_columns) < 2:
        return [], (x0, y0, x1, y1)
    first, last = int(ink_columns[0]), int(ink_columns[-1])
    line_height = y1 - y0
    minimum_gap = max(3.0, height_fraction * line_height)
    gaps = []
    run_start = None
    for x in range(first, last + 1):
        if not columns_with_ink[x] and run_start is None:
            run_start = x
        elif columns_with_ink[x] and run_start is not None:
            if x - run_start >= minimum_gap:
                gaps.append((x0 + run_start, x0 + x - 1))
            run_start = None
    return gaps, (x0, y0, x1, y1)


def _restore_line_text(tokens, total_steps, width_ratio, max_width_ratio, box, gray, get_display):
    """Return logical-order line text with word spaces restored from image gaps."""
    if not tokens:
        return ""
    x0, y0, x1, y1 = box
    gaps, cropbox = _line_gaps(gray, box)
    valid_steps = max(1.0, total_steps * min(1.0, (width_ratio / max_width_ratio) if max_width_ratio > 0 else 1.0))
    width = max(1.0, float(cropbox[2] - cropbox[0]))

    if not gaps:
        return get_display("".join(c for _t, c in tokens))

    clean = [(t, c, min(1.0, (t + 0.5) / valid_steps)) for t, c in tokens if c != " "]
    if len(clean) < 2:
        return get_display("".join(c for _t, c, _f in clean))

    gap_centers = [
        ((ga - cropbox[0]) + (gb - cropbox[0])) / 2.0 / width
        for (ga, gb) in gaps
    ]
    boundaries = [
        (clean[i - 1][2] + clean[i][2]) / 2.0
        for i in range(1, len(clean))
    ]
    insert_at = set()
    for center in gap_centers:
        best = min(range(len(boundaries)), key=lambda k: abs(boundaries[k] - center))
        insert_at.add(best + 1)

    out = []
    for i, (_t, c, _f) in enumerate(clean):
        if i in insert_at:
            out.append(" ")
        out.append(c)
    return get_display("".join(out))


def recognize(image, use_cls=False, lang="arabic", engine_type="onnxruntime"):
    global _engine
    import numpy as np
    from bidi.algorithm import get_display

    started = time.perf_counter()
    if _engine is None:
        _engine = build_engine(_model_dir, use_cls=use_cls, lang=lang, engine_type=engine_type)
    _probe["batches"] = []
    _probe["img_sizes"] = []
    _probe["enabled"] = True
    try:
        result = _engine(image)
    finally:
        _probe["enabled"] = False

    txts = list(result.txts or [])
    scores = list(result.scores or [])
    boxes = None if result.boxes is None else result.boxes.tolist()
    texts = list(txts)

    # Map recognizer rows (sorted by crop width) back to detected line boxes.
    try:
        sizes = _probe["img_sizes"]
        batches = _probe["batches"]
        if sizes and batches and len(sizes) == len(txts) and boxes is not None and len(boxes) == len(txts):
            widths = np.array([w / float(h) for (w, h) in sizes])
            order = list(np.argsort(widths))
            rows = []
            for batch in batches:
                for ri, row in enumerate(batch["rows"]):
                    wr = batch["wrs"][ri] if ri < len(batch["wrs"]) else float(widths[0])
                    rows.append((row, batch["T"], wr, batch["max_wh"]))
            if len(rows) == len(txts):
                gray = None
                try:
                    import cv2
                    gray = cv2.imread(str(image), cv2.IMREAD_GRAYSCALE)
                except Exception:
                    gray = None
                if gray is not None:
                    restored = [None] * len(txts)
                    for p, (row, T, wr, max_wh) in enumerate(rows):
                        orig = order[p]
                        raw = "".join(c for _t, c in row)
                        if not raw.strip():
                            restored[orig] = ""
                            continue
                        points = boxes[orig]
                        xs = [float(pt[0]) for pt in points]
                        ys = [float(pt[1]) for pt in points]
                        box = (min(xs), min(ys), max(xs), max(ys))
                        restored[orig] = _restore_line_text(row, T, wr, max_wh, box, gray, get_display)
                    texts = [t if t is not None else get_display(raw) for t, raw in zip(restored, txts)]
                else:
                    texts = [get_display(t) for t in txts]
            else:
                texts = [get_display(t) for t in txts]
        else:
            texts = [get_display(t) for t in txts]
    except Exception:
        texts = [get_display(t) for t in txts]

    lines = []
    for index, text in enumerate(texts):
        if not text or not text.strip():
            continue
        x0 = y0 = 0.0
        x1 = y1 = 0.0
        if boxes is not None and index < len(boxes):
            points = boxes[index]
            xs = [float(p[0]) for p in points]
            ys = [float(p[1]) for p in points]
            x0, x1 = min(xs), max(xs)
            y0, y1 = min(ys), max(ys)
        lines.append({
            "text": text,
            "box": [x0, y0, x1, y1],
            "conf": float(scores[index]) if index < len(scores) else 0.0,
        })
    return {
        "ok": True,
        "text": "\n".join(line["text"] for line in lines),
        "lines": lines,
        "seconds": round(time.perf_counter() - started, 3),
    }


def main():
    global _model_dir
    from pathlib import Path

    if len(sys.argv) < 2:
        raise SystemExit("usage: worker.py <model_dir>")
    _model_dir = Path(sys.argv[1])
    from rapidocr.utils.utils import validate_rtl_dependency
    validate_rtl_dependency()
    send({"ok": True, "ready": True})
    for raw in sys.stdin:
        line = raw.strip()
        if not line:
            continue
        try:
            request = json.loads(line)
            if request.get("verify"):
                global _engine
                if _engine is None:
                    _engine = build_engine(_model_dir)
                send({"ok": True, "verified": True})
                continue
            send(recognize(
                request["image"],
                use_cls=bool(request.get("use_cls", False)),
                lang=str(request.get("lang", "arabic")),
                engine_type=str(request.get("engine_type", "onnxruntime")),
            ))
        except Exception as exc:
            send({"ok": False, "error": f"{type(exc).__name__}: {exc}",
                  "trace": traceback.format_exc(limit=4)})


if __name__ == "__main__":
    main()
