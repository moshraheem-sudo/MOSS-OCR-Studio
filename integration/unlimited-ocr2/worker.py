"""Persistent GPU bridge to Baidu Unlimited-OCR 2.

Reads one JSON request per line from stdin and writes one JSON response per
line. The model files and the Python runtime are local; no download or network
access happens inside the worker. The model is loaded once and kept loaded
between requests so chunked multi-page inference does not reload it.

Requires an NVIDIA GPU with CUDA and a Python 3.10 runtime that has
torch (CUDA), transformers, tokenizers, huggingface-hub, addict, einops and
easydict installed. CPU inference is not supported by the upstream model.
"""
import json
import os
import sys
import time
import traceback
from pathlib import Path

if hasattr(sys.stdin, "reconfigure"):
    sys.stdin.reconfigure(encoding="utf-8", errors="replace")
if hasattr(sys.stdout, "reconfigure"):
    sys.stdout.reconfigure(encoding="utf-8", errors="strict")
if hasattr(sys.stderr, "reconfigure"):
    sys.stderr.reconfigure(encoding="utf-8", errors="replace")

os.environ.setdefault("OMP_NUM_THREADS", "4")
os.environ.setdefault("MKL_NUM_THREADS", "4")

_MODEL_DIR = None
_MODEL = None
_TOKENIZER = None
_DTYPE = None


def send(payload):
    sys.stdout.write(json.dumps(payload, ensure_ascii=False) + "\n")
    sys.stdout.flush()


def gpu_info():
    try:
        import torch
        if not torch.cuda.is_available():
            return {"cuda": False, "name": None, "vram_gb": 0.0, "torch": torch.__version__}
        props = torch.cuda.get_device_properties(0)
        return {"cuda": True, "name": props.name, "vram_gb": round(props.total_memory / (1024 ** 3), 2),
                "torch": torch.__version__, "cuda_version": str(torch.version.cuda)}
    except Exception as exc:
        return {"cuda": False, "name": None, "vram_gb": 0.0, "error": str(exc)}


def load_model(model_dir, dtype_name="bfloat16", force_fp16=False):
    global _MODEL, _TOKENIZER, _DTYPE
    if _MODEL is not None and _TOKENIZER is not None:
        return _MODEL, _TOKENIZER
    import torch
    from transformers import AutoModel, AutoTokenizer

    if not torch.cuda.is_available():
        raise RuntimeError("CUDA is not available in PyTorch; Unlimited-OCR 2 requires an NVIDIA GPU.")

    model_dir = str(model_dir)
    tokenizer = AutoTokenizer.from_pretrained(model_dir, trust_remote_code=True)
    use_bf16 = (not force_fp16) and torch.cuda.is_bf16_supported()
    dtype = torch.bfloat16 if use_bf16 else torch.float16
    model = (AutoModel.from_pretrained(model_dir, trust_remote_code=True, use_safetensors=True,
                                       torch_dtype=dtype).eval().cuda())
    _MODEL = model
    _TOKENIZER = tokenizer
    _DTYPE = "bfloat16" if use_bf16 else "float16"
    return model, tokenizer


def verify(model_dir, sample_image):
    model, tokenizer = load_model(model_dir)
    import torch
    torch.cuda.reset_peak_memory_stats()
    t0 = time.perf_counter()
    res = model.infer(tokenizer, image_file=str(sample_image), output_path="", save_results=False, return_dict=True)
    text = res.get("text", "") if isinstance(res, dict) else str(res)
    num_tokens = len(res.get("token_ids", [])) if isinstance(res, dict) else 0
    peak = torch.cuda.max_memory_allocated() / (1024 ** 3)
    if not text or not text.strip():
        raise RuntimeError("Unlimited-OCR 2 returned empty text on the verification sample.")
    return {"text": text, "num_tokens": num_tokens, "seconds": round(time.perf_counter() - t0, 3),
            "peak_vram_gb": round(peak, 2), "dtype": _DTYPE}


def infer_one(model_dir, image, output_path="", force_fp16=False, **kwargs):
    model, tokenizer = load_model(model_dir, force_fp16=force_fp16)
    import torch
    torch.cuda.reset_peak_memory_stats()
    t0 = time.perf_counter()
    res = model.infer(tokenizer, image_file=str(image), output_path=str(output_path) if output_path else "",
                      save_results=bool(output_path), return_dict=True, **kwargs)
    text = res.get("text", "") if isinstance(res, dict) else str(res)
    num_tokens = len(res.get("token_ids", [])) if isinstance(res, dict) else 0
    peak = torch.cuda.max_memory_allocated() / (1024 ** 3)
    return {"text": text, "num_tokens": num_tokens, "seconds": round(time.perf_counter() - t0, 3),
            "peak_vram_gb": round(peak, 2), "dtype": _DTYPE}


def infer_multi(model_dir, images, output_path="", force_fp16=False, **kwargs):
    model, tokenizer = load_model(model_dir, force_fp16=force_fp16)
    import torch
    torch.cuda.reset_peak_memory_stats()
    t0 = time.perf_counter()
    text, num_tokens = model.infer_multi(tokenizer, image_files=[str(p) for p in images],
                                        output_path=str(output_path) if output_path else "",
                                        save_results=bool(output_path), **kwargs)
    peak = torch.cuda.max_memory_allocated() / (1024 ** 3)
    page_markers = text.count("<PAGE>") if len(images) > 1 else (1 if text.strip() else 0)
    return {"text": text, "num_tokens": int(num_tokens) if num_tokens is not None else 0,
            "seconds": round(time.perf_counter() - t0, 3), "peak_vram_gb": round(peak, 2),
            "dtype": _DTYPE, "page_markers": page_markers, "page_count": len(images)}


def main():
    global _MODEL_DIR, _MODEL, _TOKENIZER
    if len(sys.argv) < 2:
        raise SystemExit("usage: worker.py <model_dir>")
    _MODEL_DIR = Path(sys.argv[1])
    send({"ok": True, "ready": True, "gpu": gpu_info(), "model_dir": str(_MODEL_DIR)})
    for raw in sys.stdin:
        line = raw.strip()
        if not line:
            continue
        try:
            request = json.loads(line)
            cmd = request.get("cmd", "infer")
            if cmd == "status":
                send({"ok": True, "gpu": gpu_info(), "loaded": _MODEL is not None})
                continue
            if cmd == "verify":
                image = request.get("image")
                if not image:
                    raise ValueError("verify requires 'image'")
                result = verify(_MODEL_DIR, image)
                send({"ok": True, "verified": True, **result})
                continue
            if cmd == "infer":
                image = request.get("image")
                if not image:
                    raise ValueError("infer requires 'image'")
                result = infer_one(_MODEL_DIR, image,
                                   output_path=request.get("output_path", ""),
                                   force_fp16=bool(request.get("force_fp16", False)),
                                   temperature=float(request.get("temperature", 0.0)),
                                   max_length=int(request.get("max_length", 131072)),
                                   max_new_tokens=request.get("max_new_tokens"))
                send({"ok": True, **result})
                continue
            if cmd == "infer_multi":
                images = request.get("images") or []
                if not images:
                    raise ValueError("infer_multi requires 'images'")
                result = infer_multi(_MODEL_DIR, images,
                                     output_path=request.get("output_path", ""),
                                     force_fp16=bool(request.get("force_fp16", False)),
                                     temperature=float(request.get("temperature", 0.0)),
                                     max_length=int(request.get("max_length", 131072)),
                                     no_repeat_ngram_size=int(request.get("no_repeat_ngram_size", 0)),
                                     ngram_window=int(request.get("ngram_window", 0)))
                send({"ok": True, **result})
                continue
            if cmd == "unload":
                _MODEL = None
                _TOKENIZER = None
                try:
                    import torch
                    torch.cuda.empty_cache()
                except Exception:
                    pass
                send({"ok": True, "unloaded": True})
                continue
            raise ValueError(f"unknown cmd: {cmd}")
        except Exception as exc:
            send({"ok": False, "error": f"{type(exc).__name__}: {exc}",
                  "trace": traceback.format_exc(limit=6)})


if __name__ == "__main__":
    main()
