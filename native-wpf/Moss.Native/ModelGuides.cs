using System.Text;

namespace Moss.Native;

/// <summary>Built-in, offline model guides. Arabic is the default language with
/// English technical names. Content is derived from verified source specs and
/// measured audit evidence; upstream claims are marked as such.</summary>
public static class ModelGuides
{
    public static string ForId(string id)
    {
        var req = ModelRequirements.ForId(id);
        var name = req?.DisplayName ?? id;
        var sb = new StringBuilder();
        sb.AppendLine($"دليل النموذج: {name}");
        sb.AppendLine(new string('─', 46));
        sb.AppendLine();
        sb.AppendLine("١. هوية النموذج");
        sb.AppendLine($"- الاسم: {name}");
        sb.AppendLine($"- المُعرّف: {id}");
        AppendIdentity(sb, id);
        sb.AppendLine();
        sb.AppendLine("٢. اللغات المدعومة");
        AppendLanguages(sb, id);
        sb.AppendLine();
        sb.AppendLine("٣. الاستخدام المناسب");
        AppendUse(sb, id);
        sb.AppendLine();
        sb.AppendLine("٤. متطلبات التثبيت");
        AppendRequirements(sb, req);
        sb.AppendLine();
        sb.AppendLine("٥. الأداء");
        AppendPerformance(sb, id);
        sb.AppendLine();
        sb.AppendLine("٦. طريقة الاستخدام");
        AppendHowTo(sb, id);
        sb.AppendLine();
        sb.AppendLine("٧. الحدود واستكشاف الأخطاء");
        AppendLimitations(sb, id);
        return sb.ToString();
    }

    static void AppendIdentity(StringBuilder sb, string id)
    {
        var line = id switch
        {
            "win-ar" or "win-en" => "- الناشر: Microsoft (Windows.Media.Ocr) · المصدر: نظام التشغيل · الترخيص: Windows",
            "native-pdf" => "- الناشر: PDFium · المصدر: pdfium.googlesource.com · الترخيص: BSD-3-Clause",
            "rapidocr" => "- الناشر: RapidOCR + monkt/paddleocr-onnx · الترخيص: Apache-2.0 · الفئة: OCR سريع عام",
            "waraqa" => "- الناشر: ieasybooks-org/waraqa · الالتزام: 6b7b57c · الترخيص: Apache-2.0 · الفئة: كتب عربية",
            "paddle" or "paddle-en" => "- الناشر: PaddleOCR PP-OCRv5 · الترخيص: Apache-2.0 · الفئة: OCR عربي/إنجليزي",
            "ocria" => "- الناشر: LlamaIndex OCRia-nano 1.5 · الترخيص: Modified OpenRAIL-M (أبحاث فقط) · الفئة: OCR CPU",
            "sq-tiny" or "sq-small" or "sq-medium" => "- الناشر: Squiddle PP-OCRv6 · الترخيص: Apache-2.0 · الفئة: OCR متعدد اللغات",
            "nuqta-0.8b" or "nuqta-4b" => "- الناشر: Nuqta Arabic OCR · الترخيص: Apache-2.0 · الفئة: OCR عربي",
            "paddleocr-vl-1.8" => "- الناشر: PaddleOCR-VL-1.8 + PP-DocLayoutV4 · الترخيص: Apache-2.0 · الفئة: تحليل مستندات",
            _ => "- راجع ملفات النموذج المثبتة للحصول على الناشر والترخيص."
        };
        sb.AppendLine(line);
    }

    static void AppendLanguages(StringBuilder sb, string id)
    {
        var (ar, en, other) = id switch
        {
            "win-ar" => ("مدعوم (حزمة ar-SA)", "غير مخصص", "لا"),
            "win-en" => ("غير مخصص", "مدعوم (حزمة en-US)", "لا"),
            "native-pdf" => ("طبقة النص المدمجة", "طبقة النص المدمجة", "أي لغة موجودة في PDF"),
            "rapidocr" => ("مدعوم", "مدعوم", "غير مُختبر"),
            "waraqa" => ("مدعوم (كتب مطبوعة)", "غير مُختبر", "غير مُختبر"),
            "paddle" => ("مدعوم", "جزئي (استخدم ملف الإنجليزية)", "غير مُختبر"),
            "paddle-en" => ("غير مخصص", "مدعوم", "غير مُختبر"),
            "ocria" => ("مدعوم", "مدعوم", "غير مُختبر"),
            "sq-tiny" or "sq-small" or "sq-medium" => ("مدعوم (ادعاء الناشر)", "مدعوم (ادعاء الناشر)", "44 لغة حسب الناشر — غير مُختبر"),
            "nuqta-0.8b" or "nuqta-4b" => ("مدعوم", "مدعوم", "مختلط عربي/إنجليزي"),
            "paddleocr-vl-1.8" => ("مدعوم", "مدعوم", "مختلط"),
            _ => ("غير محدد", "غير محدد", "غير محدد")
        };
        sb.AppendLine($"- العربية: {ar}");
        sb.AppendLine($"- الإنجليزية: {en}");
        sb.AppendLine($"- لغات أخرى: {other}");
    }

    static void AppendUse(StringBuilder sb, string id)
    {
        var use = id switch
        {
            "win-ar" or "win-en" => "مستندات مطبوعة عامة عند توفر حزمة اللغة في Windows.",
            "native-pdf" => "ملفات PDF التي تحتوي طبقة نص؛ الصفحات الممسوحة تحتاج محرك OCR.",
            "rapidocr" => "صفحات عربية/إنجليزية بسيطة وسريعة، وعلى أجهزة ضعيفة الذاكرة.",
            "waraqa" => "الكتب العربية المطبوعة الحديثة والقديمة.",
            "paddle" => "النصوص العربية المطبوعة العامة.",
            "paddle-en" => "النصوص الإنجليزية المطبوعة.",
            "ocria" => "صفحات عربية وإنجليزية مطبوعة بنموذج ONNX خفيف.",
            "sq-tiny" or "sq-small" or "sq-medium" => "نصوص عربية وإنجليزية مطبوعة مع كاشف PP-OCRv5 المشترك.",
            "nuqta-0.8b" => "العربية المطبوعة مع التشكيل والنصوص المختلطة.",
            "nuqta-4b" => "ملفات ومستندات عربية متقدمة (ملف اختياري كبير).",
            "paddleocr-vl-1.8" => "تحليل المستندات: التخطيط، الجداول، المعادلات، الترتيب.",
            _ => "راجع وصف النموذج."
        };
        sb.AppendLine(use);
        sb.AppendLine("- الخط اليدوي: غير مُتحقق منه لأي نموذج في هذا التطبيق.");
    }

    static void AppendRequirements(StringBuilder sb, ModelRequirement? req)
    {
        if (req is null) { sb.AppendLine("- راجع صفحة Model Manager."); return; }
        if (req.IsSystemEngine)
        {
            sb.AppendLine("- لا يحتاج تنزيل. محرك نظام جاهز.");
            return;
        }
        sb.AppendLine($"- حجم التنزيل التقريبي: {req.EstimatedDownloadMb:F0} MB");
        sb.AppendLine($"- الحجم على القرص التقريبي: {req.EstimatedDiskMb:F0} MB");
        sb.AppendLine($"- وقت التشغيل المطلوب: {req.Runtime}");
        sb.AppendLine($"- الحد الأدنى للذاكرة (RAM): {req.MinimumRamGb:F0} GB · الموصى به: {req.RecommendedRamGb:F0} GB");
        sb.AppendLine("- المعالج: x64 CPU (AVX2 مستحسن).");
        sb.AppendLine($"- GPU/VRAM: {(req.GpuSupported ? "يدعم GPU مدعوم (اختياري)" : "CPU فقط (المسار الموثق)")}");
        sb.AppendLine("- التثبيت لأول مرة يحتاج اتصال إنترنت لتنزيل النموذج/وقت التشغيل.");
    }

    static void AppendPerformance(StringBuilder sb, string id)
    {
        var measured = id switch
        {
            "win-ar" or "win-en" => "قياس CER/WER غير مُسجل؛ التحقق الوظيفي نجح (ar-SA, en-US).",
            "native-pdf" => "استخراج نص PDF المدمج؛ لا يوجد OCR.",
            "waraqa" => "تم التحقق من استدلال عربي حقيقي في جلسات سابقة (~2 ثانية، ذروة ~590 MB). CER/WER غير مُسجل.",
            "rapidocr" => "جلسة توفير/تشغيل سابقة ناجحة؛ سرعة/ذاكرة مقاسة غير مسجلة بالكامل.",
            "paddle" => "الملفات مثبتة (5/5) مع بصمة تحقق؛ قياس CER/WER غير مُسجل.",
            _ => "لم تُسجل قياسات CER/WER/زمن/ذاكرة لهذا النموذج بعد."
        };
        sb.AppendLine($"- قياس محلي: {measured}");
        sb.AppendLine("- أرقام الناشر (إن وجدت) منفصلة عن قياسات هذا التطبيق.");
    }

    static void AppendHowTo(StringBuilder sb, string id)
    {
        sb.AppendLine("- القدرات الرئيسية: OCR للصور وPDF متعدد الصفحات + مقارنة المحركات + تصدير متعدد الصيغ؛ راجع القسم ٣ للاستخدام المناسب.");
        sb.AppendLine("- التثبيت: افتح Model Manager ← اضغط Download/Install مع مراجعة الحجم والترخيص، أو استخدم Quick Setup للتثبيت التلقائي بعد الموافقة.");
        sb.AppendLine("- الاختيار: اختر النموذج من قائمة Engine، أو اضغط Set Default.");
        sb.AppendLine("- الصور: افتح صورة أو الصقها ثم Extract Text.");
        sb.AppendLine("- PDF: افتح ملف PDF واختر نطاق الصفحات ثم Extract Text.");
        sb.AppendLine("- المعالجة متعددة الصفحات: اختر Entire document أو Page range ثم Extract Text؛ يمكن الإلغاء وإعادة المحاولة للصفحات الفاشلة مع حفظ النتائج لكل صفحة.");
        sb.AppendLine("- التصدير: File/Export ← TXT وMarkdown وDOCX وRTF؛ وPDF قابل للبحث عبر أداة ocrgraft الاختيارية.");
        sb.AppendLine("- التحقق: زر Verify في Model Manager يشغّل استدلال OCR حقيقي؛ لا يصبح النموذج Ready إلا بعد النجاح.");
        sb.AppendLine("- الإصلاح والاستعادة: زر Repair/Download يعيد تنزيل الملفات الناقصة أو التالفة فقط مع التحقق من البصمات؛ التنزيلات الجزئية تُستأنف.");
        sb.AppendLine("- العمل دون اتصال: بعد تثبيت النموذج ووقت التشغيل، يعمل الاستدلال محليًا دون إنترنت.");
        sb.AppendLine("- الرسوم التوضيحية: تُعرض الإرشادات داخل النافذة مباشرة؛ لقطات الشاشة في مجلد audit/screenshots.");
    }

    static void AppendLimitations(StringBuilder sb, string id)
    {
        var limits = id switch
        {
            "waraqa" => "ضعيف في الجداول متعددة الأعمدة والنماذج المائية الثقيلة.",
            "paddleocr-vl-1.8" => "قد يخطئ في العناوين/الحواشي العربية؛ يحتاج ذاكرة أكبر.",
            "nuqta-4b" => "يحتاج ~6 GB RAM على الأقل؛ لا يُنزّل تلقائيًا.",
            _ => "جودة القياس (CER/WER) لم تُسجل بعد لبعض النماذج."
        };
        sb.AppendLine($"- قيود معروفة: {limits}");
        sb.AppendLine("- فشل التثبيت: تحقق من الاتصال، المساحة الحرة، وتوفر وقت التشغيل.");
        sb.AppendLine("- نقص الذاكرة/VRAM: أغلق التطبيقات الأخرى أو استخدم نموذجًا أخف.");
        sb.AppendLine("- أنواع الملفات: الصور الشائعة و PDF المدعومة؛ الأنواع غير المدعومة تُرفض بوضوح.");
    }
}
