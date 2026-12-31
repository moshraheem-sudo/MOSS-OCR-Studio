using System.Text;
using System.Text.RegularExpressions;

namespace Moss.Native;

/// <summary>
/// Offline Arabic OCR post-processor inspired by CAMeL-Lab/arafix_ocr, SymSpell
/// word segmentation, and PyArabic normalization rules.
/// Repairs:
///   1. Presentation forms (NFKC), tatweel, zero-width & bidi control artifacts.
///   2. Fragmented / spaced-out Arabic letters and split word tails (e.g. "الأما ن" -> "الأمان").
///   3. Glued / merged Arabic words via orthographic boundaries (ة / ى never appear mid-word)
///      plus dynamic-programming (Viterbi) segmentation backed by a built-in core Arabic lexicon
///      and a self-learned lexicon from the current document.
///   4. Arabic punctuation and bracket spacing plus optional line merging.
/// Pure C#, zero external Python dependency, works offline on any Windows PC.
/// </summary>
internal static partial class ArabicTextPostProcessor
{
    internal sealed record Options(
        bool StripDiacritics = false,
        bool MergeWrappedLines = true,
        bool ConvertDigits = false,
        bool SearchMode = false,
        bool FixWordSplits = true,
        bool SplitMergedWords = true);

    [GeneratedRegex(@"```[\s\S]*?```|`[^`\r\n]*`|https?://[^\s<>]+", RegexOptions.IgnoreCase)]
    private static partial Regex Protected();

    [GeneratedRegex(@"[ \t]*([،؛؟])[ \t]*")]
    private static partial Regex ArabicPunctuation();

    [GeneratedRegex(@"[ \t]+(?=[\)\]\}])|(?<=[\(\[\{])[ \t]+")]
    private static partial Regex BracketSpace();

    [GeneratedRegex(@"[ \t]{2,}")]
    private static partial Regex MultiSpace();

    [GeneratedRegex(@"[\u0621-\u064A\u0671]{2,}")]
    private static partial Regex ArabicWordToken();

    // High-frequency Modern Standard Arabic + academic/research core lexicon
    // used for Viterbi word segmentation and split-letter rejoining.
    static readonly HashSet<string> CoreLexicon = new(StringComparer.Ordinal)
    {
        // Prepositions, particles, conjunctions, pronouns, demonstratives
        "في", "من", "إلى", "الى", "على", "عن", "مع", "عند", "بين", "حول", "دون", "بدون", "خلال",
        "ضمن", "نحو", "تجاه", "قبل", "بعد", "منذ", "حتى", "فوق", "تحت", "أمام", "امام", "خلف",
        "ضد", "عبر", "وفق", "وفقا", "حسب", "رغم", "مثل", "كذلك", "أيضا", "ايضا", "بشكل", "بطريقة",
        "لذلك", "بذلك", "كذلك", "وهو", "وهي", "وهم", "وهذا", "وهذه", "فهو", "فهي", "كما", "بما",
        "عما", "مما", "فيما", "حيث", "إذا", "اذا", "إن", "أن", "ان", "لأن", "لان", "لكن", "ولكن",
        "بل", "أو", "او", "أم", "ام", "ثم", "فإن", "قد", "لقد", "سوف", "لم", "لن", "لا", "ليس",
        "ليست", "غير", "سوى", "إلا", "الا", "ما", "ماذا", "من", "متى", "أين", "كيف", "لماذا",
        "كم", "أي", "اي", "كل", "بعض", "جميع", "معظم", "أكثر", "اكثر", "أقل", "اقل", "كثير",
        "قليل", "جدا", "هنا", "هناك", "الآن", "الان", "هذا", "هذه", "ذلك", "تلك", "هؤلاء", "أولئك",
        "الذي", "التي", "الذين", "اللذان", "اللتان", "اللواتي", "اللاتي", "هو", "هي", "هم", "هن",
        "نحن", "أنا", "انا", "أنت", "انت", "أنتم", "لهم", "له", "لها", "بها", "به", "بهم", "فيها",
        "فيه", "فيهم", "منها", "منه", "منهم", "إليها", "إليه", "إليهم", "عليها", "عليه", "عليهم",
        "عنها", "عنه", "عنهم", "معها", "معه", "معهم", "بينها", "بينهما", "بينهم", "كلها", "كله",
        "لدى", "لديه", "لديها", "لديهم", "عندما", "بينما", "طالما", "كلما", "بعدما", "قبلما",
        "خاصة", "عامة", "أساسا", "حيث", "أنها", "انها", "أنه", "انه", "أنهم", "انهم", "إنها", "إنه",
        "لأنها", "لأنه", "كان", "كانت", "كانوا", "يكون", "تكون", "نكون", "يكن", "تكن", "أصبح",
        "أصبحت", "يصبح", "تصبح", "ظل", "ظلت", "يبقى", "تبقى", "بقي", "صار", "بات", "يمثل", "تمثل",
        "يعد", "تعد", "يعتبر", "تعتبر", "يشير", "تشير", "يؤدي", "تؤدي", "يهدف", "تهدف", "يساعد",
        "تساعد", "يساهم", "تساهم", "ساهم", "ساهمت", "يعمل", "تعمل", "يمكن", "لايمكن", "يجب", "ينبغي",
        "يظهر", "تظهر", "يوضح", "توضح", "يبين", "تبين", "يعتمد", "تعتمد", "اعتمد", "اعتمدت",
        "يتطلب", "تتطلب", "يتعلق", "تتعلق", "يتضمن", "تتضمن", "تضمن", "تضمنت", "يحتوي", "تحتوي",
        "يتكون", "تتكون", "يتم", "تتم", "تم", "تمت", "يقوم", "تقوم", "قام", "قامت", "يستخدم",
        "تستخدم", "استخدم", "استخدمت", "يوفر", "توفر", "وفر", "وفرت", "يحقق", "تحقق", "حقق", "حققت",
        "يعزز", "تعزز", "عزز", "عززت", "يؤثر", "تؤثر", "أثر", "أثرت", "يحافظ", "تحافظ", "حافظ",
        "يستمر", "تستمر", "ينتج", "تنتج", "نتج", "نتجت", "يبدأ", "تبدأ", "بدأ", "ينتهي", "تنتهي",
        "تتيح", "يتيح", "تسمح", "يسمح", "تفرض", "يفرض", "تدعم", "يدعم", "توجه", "يوجه", "ترتبط",
        "يرتبط", "تختلف", "يختلف", "تتنوع", "يتنوع", "تتأثر", "يتأثر", "تتطلب", "تعكس", "يعكس",
        "يدل", "تدل", "يشمل", "تشمل", "شمل", "شملت", "يدرس", "تدرس", "درس", "تناول", "تناولت",
        "أشار", "أشارت", "أكد", "أكدت", "أوضح", "أوضحت", "خلص", "خلصت", "استنتج", "استنتجت",
        "اقترح", "اقترحت", "أوصى", "أوصت", "قدم", "قدمت", "عرض", "عرضت", "ناقش", "ناقشت",
        "حلل", "حللت", "طور", "طورت", "سعى", "سعت", "برز", "برزت", "شهد", "شهدت", "طرح", "طرحت",
        "جاء", "جاءت", "أدى", "أدت", "أظهر", "أظهرت", "استند", "استندت", "ركز", "ركزت", "اهتم",
        "دعا", "وجد", "وجدت", "رأت", "رأى", "ذات", "ذو", "ذي", "أول", "اول", "أولى", "ثاني",
        "ثانية", "ثالث", "ثالثة", "رابع", "رابعة", "أخرى", "اخرى", "آخر", "اخر", "آخرين",

        // Academic, thesis, structure & research vocabulary
        "الفصل", "فصل", "البحث", "بحث", "الدراسة", "دراسة", "المقدمة", "مقدمة", "الخاتمة", "خاتمة",
        "المستخلص", "مستخلص", "الملخص", "ملخص", "النتائج", "نتائج", "التوصيات", "توصيات",
        "الاستنتاجات", "استنتاجات", "المقترحات", "مقترحات", "المصادر", "مصادر", "المراجع", "مراجع",
        "الملاحق", "ملاحق", "فهرس", "المحتويات", "محتويات", "الجداول", "جداول", "الجدول", "جدول",
        "الأشكال", "أشكال", "الشكل", "شكل", "المخططات", "مخططات", "الصور", "صور", "الصورة", "صورة",
        "الصفحة", "صفحة", "الرقم", "رقم", "العنوان", "عنوان", "الموضوع", "موضوع", "الهدف", "هدف",
        "الأهداف", "أهداف", "المشكلة", "مشكلة", "الفرضية", "فرضية", "الفرضيات", "فرضيات",
        "المنهج", "منهج", "المنهجية", "منهجية", "الأسلوب", "أسلوب", "الأساليب", "أساليب",
        "الطريقة", "طريقة", "الإطار", "إطار", "النظري", "نظري", "العملي", "عملي", "التطبيقي", "تطبيقي",
        "الوصفي", "وصفي", "التحليلي", "تحليلي", "التجريبي", "تجريبي", "المقارن", "مقارن", "الميداني",
        "الاستبانة", "استبانة", "استمارة", "العينة", "عينة", "العينات", "عينات", "التحليل", "تحليل",
        "البيانات", "بيانات", "المعلومات", "معلومات", "المتغير", "متغير", "المتغيرات", "متغيرات",
        "المعيار", "معيار", "المعايير", "معايير", "المؤشر", "مؤشر", "المؤشرات", "مؤشرات",
        "المستوى", "مستوى", "المستويات", "مستويات", "الدرجة", "درجة", "النسبة", "نسبة", "النسب",
        "القيمة", "قيمة", "القيم", "قيم", "الأهمية", "أهمية", "التأثير", "تأثير", "الدور", "دور",
        "العلاقة", "علاقة", "الفرق", "فرق", "المقارنة", "مقارنة", "التقييم", "تقييم", "القياس", "قياس",
        "الأداة", "أداة", "الأدوات", "أدوات", "أدوات", "التقنية", "تقنية", "التقنيات", "تقنيات",
        "الآلية", "آلية", "الآليات", "آليات", "المفهوم", "مفهوم", "المفاهيم", "مفاهيم", "التعريف",
        "المصطلح", "مصطلح", "المصطلحات", "مصطلحات", "الخصائص", "خصائص", "الصفة", "صفة", "الصفات",
        "الأنماط", "أنماط", "النمط", "نمط", "الأنواع", "أنواع", "النوع", "نوع", "الجوانب", "جوانب",
        "الجانب", "جانب", "المحور", "محور", "المحاور", "محاور", "العنصر", "عنصر", "العناصر", "عناصر",
        "المبدأ", "مبدأ", "المبادئ", "مبادئ", "المرتكز", "مرتكز", "المرتكزات", "مرتكزات",
        "استراتيجية", "استراتيجيات", "الاستراتيجية", "الاستراتيجيات", "الاستدامة", "استدامة",
        "الحفاظ", "حفاظ", "التأهيل", "تأهيل", "الترميم", "ترميم", "الصيانة", "صيانة", "الحماية",
        "الإدارة", "إدارة", "التطوير", "تطوير", "التصميم", "تصميم", "التخطيط", "تخطيط", "التنفيذ",
        "التحول", "تحول", "الرقمي", "رقمي", "الرقمية", "رقمية", "الذكاء", "ذكاء", "الاصطناعي",
        "اصطناعي", "التكنولوجيا", "تكنولوجيا", "التكنولوجي", "تكنولوجي", "التكنولوجية", "تكنولوجية",
        "الهندسة", "هندسة", "العمارة", "عمارة", "المعماري", "معماري", "المعمارية", "معمارية",
        "المبنى", "مبنى", "المباني", "مباني", "التاريخي", "تاريخي", "التاريخية", "تاريخية",
        "التراثي", "تراثي", "التراثية", "تراثية", "التراث", "تراث", "الهوية", "هوية", "الحضارة",
        "الحضارية", "حضارية", "الثقافة", "ثقافة", "الثقافية", "ثقافية", "البيئة", "بيئة", "البيئية",
        "الوظيفي", "وظيفي", "الوظيفية", "وظيفية", "الجمالي", "جمالي", "الجمالية", "جمالية",
        "الهيكلي", "هيكلي", "الهيكلية", "هيكلية", "المتانتة", "المتانة", "الأداء", "أداء", "الجمال",
        "الطراز", "طراز", "الطرازي", "طرازي", "الطرازية", "طرازية", "الشكلي", "شكلي", "الشكلية",
        "البناء", "بناء", "الإنشاء", "إنشاء", "المواد", "مواد", "المادية", "مادية", "المكان", "مكان",
        "الزمان", "زمان", "الزمن", "زمن", "الواقع", "واقع", "الواقعية", "واقعية", "الحديث", "حديث",
        "الحديثة", "حديثة", "المعاصر", "معاصر", "المعاصرة", "معاصرة", "القديم", "قديم", "القديمة",
        "الجديد", "جديد", "الجديدة", "جديدة", "الداخل", "داخل", "الداخلي", "داخلي", "الداخلية",
        "الخارج", "خارج", "الخارجي", "خارجي", "الخارجية", "خارجية", "العام", "عام", "العامة", "عامة",
        "الخاص", "خاص", "الخاصة", "خاصة", "الأمان", "أمان", "السلامة", "سلامة", "الخطر", "خطر",
        "المخاطر", "مخاطر", "الأضرار", "أضرار", "الضرر", "ضرر", "التدخل", "تدخل", "التدخلات",
        "التغيرات", "تغيرات", "التغيير", "تغيير", "الظروف", "ظروف", "العوامل", "عوامل", "الأسباب",
        "الجهود", "جهود", "المسيرة", "مسيرة", "العمل", "عمل", "الأعمال", "أعمال", "المشروع", "مشروع",
        "المشاريع", "مشاريع", "النظام", "نظام", "الأنظمة", "أنظمة", "البرنامج", "برنامج", "البرامج",
        "التطبيق", "تطبيق", "التطبيقات", "تطبيقات", "المجال", "مجال", "المجالات", "مجالات",
        "القطاع", "قطاع", "الجامعة", "جامعة", "الكلية", "كلية", "القسم", "قسم", "الرسالة", "رسالة",
        "الأطروحة", "أطروحة", "الباحث", "باحث", "المشرف", "مشرف", "المشرفة", "مشرفة", "اللجنة",
        "لجنة", "المناقشة", "مناقشة", "الأساتذة", "أساتذة", "الطالب", "طالب", "العراق", "عراق",
        "جمهورية", "وزارة", "التعليم", "العالي", "العلمي", "العلمية", "التكنولوجية", "بغداد",
        "مقدمة", "تقديم", "بالإضافة", "بالاضافة", "فضلا", "إضافة", "إلى", "تجاه", "علاوة",
        "الإنسان", "إنسان", "الإنسانية", "إنسانية", "المجتمع", "مجتمع", "الوطن", "وطن", "الوطني",
        "المدينة", "مدينة", "المدن", "مدن", "الواجهة", "واجهة", "الواجهات", "واجهات", "الزخرفية",
        "التفاصيل", "تفاصيل", "تفصيل", "الإضاءة", "إضاءة", "إنتاج", "إعادة", "استشعار", "إنترنت",
        "الأشياء", "أشياء", "التكيف", "تكيف", "التكيفي", "تكيفي", "التكيفية", "تكيفية", "الوقائي",
        "الوقائية", "وقائية", "المستدام", "مستدام", "المستدامة", "مستدامة", "الإرث", "إرث", "الحضاري",
        "ثلاثي", "ثلاثية", "الأبعاد", "أبعاد", "ثنائي", "ثنائية", "النماذج", "نماذج", "النموذج",
        "الحلول", "حلول", "الحل", "حل", "القدرة", "قدرة", "الكفاءة", "كفاءة", "الجودة", "جودة",
        "الدقة", "دقة", "السرعة", "سرعة", "التكلفة", "تكلفة", "الوقت", "وقت", "الجهد", "جهد",
        "التحديات", "تحديات", "الصعوبات", "صعوبات", "المشكلات", "مشكلات", "الملاحظات", "ملاحظات",
        "اللغة", "لغة", "العربية", "عربية", "لغويا", "اصطلاحا", "شكر", "الشكر", "التقدير", "تقدير",
        "الإهداء", "إهداء", "إقرار", "الإقرار", "المصادقة", "مصادقة", "موافقة", "الآية", "القرآنية",
        "الله", "محمد", "رسول", "عليه", "وسلم", "تعالى", "سبحانه", "الحمد", "والامتنان", "والدعم",
        "الأسرة", "الأهل", "الأصدقاء", "الأحبة", "الأخوة", "الأخوات", "إخوتي", "أخواتي", "والدي",
        "والدتي", "زوجي", "زوجتي", "أبنائي", "شهداء", "العزيز", "الكرام", "الأفاضل", "الفاضل",
        "المتواضع", "خير", "الجزاء", "وفقني", "أعانني", "هداني", "الشاملة", "الفعالة", "اللازمة",
        "المناسبة", "المحددة", "المختارة", "المختلفة", "المتعددة", "المتنوعة", "المرتبطة", "المؤثرة",
        "الناتجة", "الخاصة", "العامة", "الأساسية", "الرئيسية", "الفرعية", "الثانوية", "الأولية",
        "الأخيرة", "السابقة", "القادمة", "الحالية", "المستقبلية", "الكبيرة", "الصغيرة", "الطويلة",
        "القصيرة", "الواضحة", "الدقيقة", "البسيطة", "المعقدة", "القوية", "الضعيفة", "المهمة",
        "الضرورية", "العميقة", "الشاملة", "الجزئية", "الكلية", "الظاهرة", "الباطنة", "المعروفة",
        "المذكورة", "الواردة", "المطروحة", "المعتمدة", "المقترحة", "المتاحة", "الممكنة", "الصحيحة",
        "الراقية", "العالية", "المنخفضة", "المرتفعة", "الأصلية", "التقليدية", "الابتكارية", "الإبداعية",
        "الجديدة", "الحديثة", "أدوات", "استراتيجيات", "بالحفاظ", "بالفاظ", "للمباني", "للمبنى",
        "التحليلية", "التوثيق", "توثيق", "الرصد", "رصد", "المراقبة", "مراقبة", "التحقق", "تحقق",
        "المعالجة", "معالجة", "التصور", "تصور", "التصميمية", "التنفيذية", "الإدارية", "المالية",
        "البشرية", "الطبيعية", "الاصطناعية", "الإلكترونية", "المتطورة", "المستمرة", "المتزايدة",
        "الحفاظ", "العلماء", "الخبراء", "الباحثين", "المختصين", "المهندسين", "المعماريين",
        "الحاجة", "الضرورة", "الأهمية", "الفائدة", "المنفعة", "الميزة", "المميزات", "العيوب",
        "القيود", "الحدود", "المجالات", "التطبيقية", "المستقبل", "الماضي", "الحاضر", "اليوم",
        "أصبح", "يزداد", "تزداد", "الاعتماد", "اعتماد", "الاستخدام", "استخدام", "الاستفادة",
        "الانتقال", "انتقال", "الوصول", "وصول", "تحقيق", "توفير", "تقديم", "تطوير", "تحسين",
        "تعزيز", "حماية", "ضمان", "إيجاد", "بناء", "إنشاء", "إعداد", "تصميم", "تحديد", "توضيح",
        "تفسير", "تقييم", "تحليل", "مقارنة", "دراسة", "فحص", "اختبار", "قياس", "عرض", "شرح",
        "ذكر", "معرفة", "فهم", "إدراك", "تمييز", "تصنيف", "تنظيم", "ترتيب", "تجميع", "تفكيك",
        "تعديل", "تحديث", "مراجعة", "تصحيح", "إصلاح", "حذف", "إضافة", "تغيير", "تحويل", "استبدال",
        "نقل", "ربط", "دمج", "فصل", "توزيع", "مشاركة", "نشر", "حفظ", "تخزين", "استرجاع", "استخراج",
        "مراحل", "المرحلة", "مرحلة", "خطوات", "الخطوة", "خطوة", "فترة", "فترات", "مدى", "نطاق",
        "حالة", "حالات", "وضع", "أوضاع", "ظاهرة", "ظواهر", "موقف", "مواقف", "سياق", "بيان",
        "نص", "نصوص", "فقرة", "فقرات", "جملة", "جمل", "كلمة", "كلمات", "حرف", "حروف", "مقطع",
        "مثال", "أمثلة", "دليل", "أدلة", "برهان", "حجة", "رأي", "آراء", "فكرة", "أفكار", "مقترح",
        "قرار", "قرارات", "تقرير", "تقارير", "وثيقة", "وثائق", "ملف", "ملفات", "كتاب", "كتب",
        "مقال", "مقالات", "ورقة", "أوراق", "مجلة", "مرجع", "مؤلف", "كاتب", "سنة", "عام", "قرن",
        "القرن", "تاريخ", "التاريخ", "ما", "كل", "أي", "مع", "بين", "عبر", "دون", "قبل", "بعد",
        "صلى", "اللهم", "ربنا", "أجمعين", "والحمد", "رب", "العالمين", "جزيل", "بكل", "الكل",
        "صون", "صوني", "الاستشعار", "التفاعلية", "الجاذبة", "التكنيكية", "التكيفي", "بواسطة",
        "مواجهة", "المواجهة", "لمواجهة", "ومواجهة", "لمعرفة", "لمعالجة", "لتوفير", "لحماية", "لتعزيز",
        "للحفاظ", "لتطوير", "لتصميم", "لتحقيق", "لإنشاء", "لإعادة", "لتقنية", "لتكنولوجيا", "التكنولوجيا",
        "ثلاثي", "الأثرية", "المتاحف", "العالم", "الحريق", "الهياكل", "الطباعة", "الأجزاء", "التالفة"
    };

    // High-confidence OCR word-split pairs (never alter legitimate words).
    static readonly (string Old, string New)[] KnownSplitPairs =
    [
        ("الأما ن", "الأمان"),
        ("الاما ن", "الأمان"),
        ("أ ما ن", "أمان"),
        ("التكنو لوجية", "التكنولوجية"),
        ("التكنو لوجيا", "التكنولوجيا"),
        ("التكنو لوجي", "التكنولوجي"),
        ("المع مارية", "المعمارية"),
        ("ال عمارة", "العمارة"),
        ("ج مهورية", "جمهورية"),
        ("الع راق", "العراق"),
        ("المو اصفات", "المواصفات"),
        ("الموا صفات", "المواصفات"),
        ("المواصفا ت", "المواصفات"),
        ("المو اصفة", "المواصفة"),
        ("الموا صفة", "المواصفة"),
        ("الدا خليه", "الداخلية"),
        ("الدا خلية", "الداخلية"),
        ("المعـ مارية", "المعمارية"),
        ("جـ مهورية", "جمهورية"),
        ("العـ راق", "العراق"),
        ("ل ميعلم", "لم يعلم"),
        ("ما لـم", "ما لم"),
    ];

    // Clitic prefixes that attach directly to Arabic stems without space.
    static readonly string[] CliticPrefixes =
    [
        "وبال", "فبال", "وكال", "فكال", "ولل", "فلل", "وال", "فال", "بال", "كال", "لل", "ال",
        "وب", "فب", "ول", "فل", "وك", "فك", "و", "ف", "ب", "ل", "ك"
    ];

    static readonly HashSet<char> StandaloneOneLetter = ['و', 'ف', 'ب', 'ل', 'ك'];

    internal static string Process(string input, Options? options = null)
    {
        options ??= new Options();
        if (string.IsNullOrEmpty(input)) return input;

        // Build a per-document self-dictionary from clean Arabic words across the whole text.
        // This lets the segmenter split glued domain terms (e.g. "الخصائصالطرازية") accurately
        // even when the term is specialized to the user's thesis/book.
        var docLexicon = BuildDocumentLexicon(input);

        var output = new StringBuilder(input.Length);
        var previous = 0;
        foreach (Match match in Protected().Matches(input))
        {
            output.Append(ProcessPlain(input[previous..match.Index], options, docLexicon));
            output.Append(match.Value);
            previous = match.Index + match.Length;
        }
        output.Append(ProcessPlain(input[previous..], options, docLexicon));
        return output.ToString();
    }

    static Dictionary<string, int> BuildDocumentLexicon(string text)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (Match m in ArabicWordToken().Matches(text))
        {
            var word = m.Value;
            if (word.Length is < 2 or > 16) continue;
            // Skip tokens that contain word-final letters in the middle (those are glued words!).
            if (ContainsMidWordFinalLetter(word)) continue;
            counts.TryGetValue(word, out var c);
            counts[word] = c + 1;
        }
        return counts;
    }

    static bool ContainsMidWordFinalLetter(string word)
    {
        for (var i = 0; i < word.Length - 1; i++)
        {
            if (word[i] is 'ة' or 'ى') return true;
        }
        return false;
    }

    static bool IsPrefixedCoreWord(string word)
    {
        foreach (var prefix in CliticPrefixes)
        {
            if (word.Length <= prefix.Length + 1) continue;
            if (!word.StartsWith(prefix, StringComparison.Ordinal)) continue;
            var stem = word[prefix.Length..];
            if (stem.Length >= 2 && CoreLexicon.Contains(stem)) return true;
            if (stem.Length >= 2 && prefix is "و" or "ف" or "ب" or "ل" or "ك" && CoreLexicon.Contains("ال" + stem))
                return true;
        }
        return false;
    }

    static bool IsKnownWord(string word, Dictionary<string, int> docLexicon)
    {
        if (word.Length == 0) return false;
        if (CoreLexicon.Contains(word)) return true;
        if (docLexicon.TryGetValue(word, out var count) && (count >= 2 || (word.Length >= 3 && word.Length <= 10 && count >= 1)))
        {
            // Avoid trusting rare garbage tokens learned as single occurrences if very long
            if (count >= 2 || word.Length <= 7) return true;
        }
        // Check clitic prefix + known stem (e.g. "والحفاظ" -> "وال" + "حفاظ" / "و" + "الحفاظ")
        foreach (var prefix in CliticPrefixes)
        {
            if (word.Length <= prefix.Length + 1) continue;
            if (!word.StartsWith(prefix, StringComparison.Ordinal)) continue;
            var stem = word[prefix.Length..];
            if (stem.Length >= 2 && (CoreLexicon.Contains(stem) || (docLexicon.TryGetValue(stem, out var sc) && sc >= 2)))
                return true;
            if (stem.Length >= 2 && prefix is "و" or "ف" or "ب" or "ل" or "ك")
            {
                var withAl = "ال" + stem;
                if (CoreLexicon.Contains(withAl) || (docLexicon.TryGetValue(withAl, out var ac) && ac >= 2))
                    return true;
            }
        }
        return false;
    }

    static double WordScore(string word, Dictionary<string, int> docLexicon)
    {
        if (word.Length == 0) return -50.0;
        if (word.Length == 1)
            return StandaloneOneLetter.Contains(word[0]) ? 1.5 : -12.0;

        double score = 0;
        var inCore = CoreLexicon.Contains(word);
        docLexicon.TryGetValue(word, out var count);

        if (inCore) score = 10.0 + word.Length * 1.4;
        else if (count >= 3) score = 9.0 + Math.Min(count, 10) * 0.4 + word.Length * 1.2;
        else if (count == 2) score = 7.5 + word.Length * 1.1;
        else
        {
            // Check prefix + known stem
            foreach (var prefix in CliticPrefixes)
            {
                if (word.Length <= prefix.Length + 1) continue;
                if (!word.StartsWith(prefix, StringComparison.Ordinal)) continue;
                var stem = word[prefix.Length..];
                if (CoreLexicon.Contains(stem) || (docLexicon.TryGetValue(stem, out var sc) && sc >= 2))
                {
                    score = 7.8 + word.Length * 1.1;
                    break;
                }
            }
        }

        if (score == 0) return -100.0; // unknown segment
        if (ContainsMidWordFinalLetter(word)) return -100.0;
        return score;
    }

    static string ProcessPlain(string input, Options options, Dictionary<string, int> docLexicon)
    {
        var text = new StringBuilder(input.Length);
        foreach (var c in input)
        {
            // Strip bidi embedding/override controls, tatweel, zero-width chars, and replacement char noise
            if (c is >= '\u202A' and <= '\u202E' or '\u0640' or '\u200B' or '\u200C' or '\u200D' or '\uFEFF') continue;
            if (options.StripDiacritics && c is >= '\u064B' and <= '\u065F') continue;
            if (c is >= '\uFB50' and <= '\uFDFF' or >= '\uFE70' and <= '\uFEFF')
                text.Append(c.ToString().Normalize(NormalizationForm.FormKC));
            else if (options.ConvertDigits && c is >= '0' and <= '9')
                text.Append((char)('\u0660' + c - '0'));
            else
                text.Append(c);
        }

        var result = text.ToString();
        if (!ContainsArabic(result)) return result;

        // Clean stray dots glued before Arabic letters (common OCR artifact)
        result = Regex.Replace(result, @"(?<=\s)\.([\u0621-\u064A])", "$1");

        // Process line-by-line so page separators and headings stay intact
        var lines = result.Replace("\r\n", "\n").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (!ContainsArabic(line)) continue;
            if (options.FixWordSplits)
            {
                line = ApplyKnownSplitPairs(line);
                line = RejoinSpacedArabicLetters(line, docLexicon);
            }
            if (options.SplitMergedWords)
            {
                line = SplitGluedArabicWords(line, docLexicon);
            }
            line = MultiSpace().Replace(line, " ").TrimEnd();
            lines[i] = line;
        }
        result = string.Join("\n", lines);

        result = ArabicPunctuation().Replace(result, m => m.Index > 0 && m.Index + m.Length < result.Length &&
            (IsArabic(result[Math.Max(0, m.Index - 1)]) || IsArabic(result[Math.Min(result.Length - 1, m.Index + m.Length)]))
                ? m.Groups[1].Value + " " : m.Value);
        result = BracketSpace().Replace(result, "");
        if (options.MergeWrappedLines) result = MergeLines(result);
        if (options.SearchMode) result = result.Replace('أ', 'ا').Replace('إ', 'ا').Replace('آ', 'ا')
            .Replace('ى', 'ي').Replace('ة', 'ه');
        return result;
    }

    static string ApplyKnownSplitPairs(string line)
    {
        foreach (var (oldVal, newVal) in KnownSplitPairs)
        {
            if (line.Contains(oldVal, StringComparison.Ordinal))
                line = line.Replace(oldVal, newVal, StringComparison.Ordinal);
        }
        return line;
    }

    /// <summary>
    /// Rejoins fragmented Arabic letter sequences such as "ا ل ع ل م ي" -> "العلمي"
    /// or broken 1-letter tails such as "الأما ن" -> "الأمان" when supported by the lexicon.
    /// </summary>
    static string RejoinSpacedArabicLetters(string line, Dictionary<string, int> docLexicon)
    {
        var tokens = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length < 2) return line;

        var result = new List<string>(tokens.Length);
        var i = 0;
        while (i < tokens.Length)
        {
            // Case 1: Run of 3+ single Arabic letters ("ا ل ن س ا ن")
            if (IsSingleArabicLetter(tokens[i]))
            {
                var j = i;
                while (j < tokens.Length && IsSingleArabicLetter(tokens[j])) j++;
                var runLen = j - i;
                if (runLen >= 3)
                {
                    var joined = string.Concat(tokens[i..j]);
                    result.Add(joined);
                    i = j;
                    continue;
                }
            }

            // Case 2: Word followed by a single detached trailing Arabic letter ("الأما ن" -> "الأمان")
            if (i + 1 < tokens.Length && IsArabicWord(tokens[i]) && IsSingleArabicLetter(tokens[i + 1]))
            {
                var candidate = tokens[i] + tokens[i + 1];
                if (!StandaloneOneLetter.Contains(tokens[i + 1][0]) &&
                    (CoreLexicon.Contains(candidate) || (docLexicon.TryGetValue(candidate, out var c) && c >= 2)))
                {
                    result.Add(candidate);
                    i += 2;
                    continue;
                }
            }

            // Case 3: Single detached leading Arabic letter before an Arabic fragment ("ا لأمان" -> "الأمان")
            if (i + 1 < tokens.Length && IsSingleArabicLetter(tokens[i]) && IsArabicWord(tokens[i + 1]))
            {
                var candidate = tokens[i] + tokens[i + 1];
                if (!StandaloneOneLetter.Contains(tokens[i][0]) &&
                    (CoreLexicon.Contains(candidate) || (docLexicon.TryGetValue(candidate, out var c) && c >= 2)))
                {
                    result.Add(candidate);
                    i += 2;
                    continue;
                }
            }

            result.Add(tokens[i]);
            i++;
        }

        return string.Join(' ', result);
    }

    /// <summary>
    /// Splits merged/glued Arabic words commonly emitted by PaddleOCR PP-OCRv5:
    ///   1. Always splits after word-final letters (ة or ى) when followed by another Arabic letter.
    ///   2. Runs Viterbi DP word segmentation on long unknown tokens using the core + document lexicon.
    /// </summary>
    static string SplitGluedArabicWords(string line, Dictionary<string, int> docLexicon)
    {
        return ArabicWordToken().Replace(line, m =>
        {
            var word = m.Value;
            // Step 1: Hard orthographic split after ة or ى when followed by another Arabic letter.
            if (ContainsMidWordFinalLetter(word))
            {
                var sb = new StringBuilder(word.Length + 4);
                for (var i = 0; i < word.Length; i++)
                {
                    sb.Append(word[i]);
                    if (i < word.Length - 1 && word[i] is 'ة' or 'ى' && IsArabicLetter(word[i + 1]))
                        sb.Append(' ');
                }
                // Recursively try DP segmentation on each resulting chunk
                var parts = sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                return string.Join(' ', parts.Select(p => SegmentTokenDp(p, docLexicon)));
            }

            // Step 2: DP segmentation for long tokens not known as a single word.
            return SegmentTokenDp(word, docLexicon);
        });
    }

    static string SegmentTokenDp(string word, Dictionary<string, int> docLexicon)
    {
        if (word.Length < 7) return word;
        if (CoreLexicon.Contains(word)) return word;
        // Do not split a valid word formed by a standard Arabic clitic prefix + known stem
        // (e.g. "بالأمان", "للمباني", "والتأهيل", "والاستدامة").
        if (IsPrefixedCoreWord(word)) return word;
        // If this exact long token appears repeatedly in the document, trust it as a real word.
        if (docLexicon.TryGetValue(word, out var freq) && freq >= 3 && word.Length <= 13) return word;

        var n = word.Length;
        var dp = new double[n + 1];
        var back = new int[n + 1];
        Array.Fill(dp, -1e9);
        Array.Fill(back, -1);
        dp[0] = 0;

        for (var i = 1; i <= n; i++)
        {
            var maxLen = Math.Min(i, 15);
            for (var len = 2; len <= maxLen; len++)
            {
                var start = i - len;
                if (dp[start] <= -1e8) continue;
                var piece = word[start..i];
                var pieceScore = WordScore(piece, docLexicon);
                if (pieceScore <= -50.0) continue;
                // Mild penalty per split so a valid single word beats an over-fragmented split
                var splitPenalty = start > 0 ? -3.5 : 0;
                var candidate = dp[start] + pieceScore + splitPenalty;
                if (candidate > dp[i])
                {
                    dp[i] = candidate;
                    back[i] = start;
                }
            }
        }

        if (dp[n] <= -1e8 || back[n] == 0) return word; // No clean multi-word split found

        // Reconstruct split parts
        var segments = new List<string>();
        var idx = n;
        while (idx > 0)
        {
            var prev = back[idx];
            if (prev < 0) return word;
            segments.Add(word[prev..idx]);
            idx = prev;
        }
        segments.Reverse();

        return segments.Count >= 2 ? string.Join(' ', segments) : word;
    }

    static string MergeLines(string text)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n');
        var output = new StringBuilder(text.Length);
        for (var i = 0; i < lines.Length; i++)
        {
            if (i > 0)
            {
                var previous = lines[i - 1].TrimEnd();
                var current = lines[i].TrimStart();
                var join = previous.Length > 0 && current.Length > 0 &&
                    IsArabic(previous[^1]) && IsArabic(current[0]) &&
                    !previous.EndsWith('؟') && !previous.EndsWith('؛') &&
                    !current.StartsWith('-') && !current.StartsWith('•');
                output.Append(join ? ' ' : '\n');
            }
            output.Append(lines[i]);
        }
        return output.ToString();
    }

    static bool IsSingleArabicLetter(string token) => token.Length == 1 && IsArabicLetter(token[0]);
    static bool IsArabicWord(string token) => token.Length >= 2 && token.All(c => IsArabicLetter(c) || c is >= '\u064B' and <= '\u065F');
    static bool IsArabicLetter(char c) => c is >= '\u0621' and <= '\u064A' or '\u0671';
    static bool ContainsArabic(string text) => text.Any(IsArabic);
    static bool IsArabic(char c) => c is >= '\u0600' and <= '\u06FF' or >= '\u0750' and <= '\u077F' or >= '\u08A0' and <= '\u08FF';
}
