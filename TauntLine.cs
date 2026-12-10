using System.Collections.Generic;

namespace presents.TeasePlay;

/// <summary>一条可审计的静态台词。ID 一旦发布不再变化。</summary>
public sealed class TauntLine
{
    public string Id { get; set; } = "";
    public string Lang { get; set; } = "";
    public string Category { get; set; } = "";
    public int Intensity { get; set; } = 2;
    public string Text { get; set; } = "";
    public string Romaji { get; set; } = "";
    public string Meaning { get; set; } = "";
    public string Tone { get; set; } = "";
    public string Pack { get; set; } = "banter";
    public string Persona { get; set; } = "neutral";

    public Dictionary<string, string> ToPayload(bool includeRomaji, bool includeTranslation)
    {
        Dictionary<string, string> payload = new()
        {
            ["line_id"] = Id,
            ["language"] = Lang,
            ["language_name"] = TauntVocabulary.LanguageName(Lang),
            ["language_native"] = TauntVocabulary.LanguageNative(Lang),
            ["category"] = Category,
            ["category_name"] = TauntVocabulary.CategoryName(Category),
            ["intensity"] = Intensity.ToString(),
            ["intensity_name"] = TauntVocabulary.IntensityName(Intensity),
            ["text"] = Text,
            ["tone"] = Tone,
            ["pack"] = Pack,
            ["persona"] = Persona
        };
        if (includeRomaji && Romaji.Length > 0) payload["romaji"] = Romaji;
        if (includeTranslation && Meaning.Length > 0) payload["translation_zh"] = Meaning;
        return payload;
    }
}

/// <summary>语言 / 情绪 / 档位的静态词表，和 lines.json 的元数据一致。</summary>
public static class TauntVocabulary
{
    public static readonly string[] Languages =
        { "ja", "zh", "tw", "en", "ko", "es", "fr", "de", "ru", "th", "vi", "id" };

    public static readonly string[] Moods =
        { "zako", "clumsy", "slow", "lose", "idle", "clingy", "praise", "gentle" };

    public static readonly string[] Intensities = { "1", "2", "3", "4", "5" };

    public static readonly string[] Packs = { "banter", "zako", "gentle", "all" };

    /// <summary>通用吐槽 / 雌小鬼 / 全部。人设中性模式只放行 banter + gentle。</summary>
    public static string NormalizePack(string? raw, string fallback = "banter")
    {
        string v = (raw ?? "").Trim().ToLowerInvariant();
        if (v.Length == 0) return fallback;
        if (v is "banter" or "neutral" or "通用" or "吐槽" or "generic") return "banter";
        if (v is "zako" or "catgirl" or "雌小鬼" or "猫娘" or "杂鱼") return "zako";
        if (v is "gentle" or "温柔" or "收住") return "gentle";
        if (v is "all" or "全部" or "混合") return "all";
        return fallback;
    }

    public static string LanguageName(string code) => code switch
    {
        "ja" => "日语", "zh" => "中文", "tw" => "繁中", "en" => "英语",
        "ko" => "韩语", "es" => "西班牙语", "fr" => "法语", "de" => "德语",
        "ru" => "俄语", "th" => "泰语", "vi" => "越南语", "id" => "印尼语",
        "mix" => "混合语言", "auto" => "自动",
        _ => code
    };

    public static string LanguageNative(string code) => code switch
    {
        "ja" => "日本語", "zh" => "中文", "tw" => "繁體中文", "en" => "English",
        "ko" => "한국어", "es" => "Español", "fr" => "Français", "de" => "Deutsch",
        "ru" => "Русский", "th" => "ไทย", "vi" => "Tiếng Việt", "id" => "Bahasa Indonesia",
        "mix" => "多语言", "auto" => "自动",
        _ => code
    };

    public static string CategoryName(string code) => code switch
    {
        "zako" => "杂鱼", "clumsy" => "手笨", "slow" => "磨蹭", "lose" => "输了",
        "idle" => "还没到", "clingy" => "黏人", "praise" => "嘴硬夸奖", "gentle" => "温柔收住",
        "auto" => "自动",
        _ => code
    };

    public static string IntensityName(int level) => level switch
    {
        1 => "轻轻调侃",
        2 => "标准损友",
        3 => "再损一点（仍然玩闹）",
        4 => "嘴更利（但不伤人）",
        5 => "玩闹到顶（最不放过你，仍不越界）",
        _ => "标准"
    };

    /// <summary>把用户/AI 口中的各种叫法归一到内部代码。</summary>
    public static string NormalizeLanguage(string? raw, string fallback = "ja")
    {
        string v = (raw ?? "").Trim().ToLowerInvariant();
        if (v.Length == 0 || v == "auto") return "auto";
        if (v == "mix" || v == "mixed" || v == "混合" || v == "多语言") return "mix";
        if (v is "ja" or "jp" or "japan" or "japanese" or "日语" or "日文" or "日本語") return "ja";
        if (v is "zh" or "cn" or "zh-cn" or "zhcn" or "中文" or "简体" or "简体中文" or "普通话") return "zh";
        if (v is "tw" or "zh-tw" or "zhtw" or "繁中" or "繁體" or "繁体中文" or "台湾话") return "tw";
        if (v is "en" or "eng" or "english" or "英语" or "英文") return "en";
        if (v is "ko" or "kr" or "korean" or "韩语" or "韓語" or "한국어") return "ko";
        if (v is "es" or "spanish" or "español" or "西班牙语") return "es";
        if (v is "fr" or "french" or "français" or "法语") return "fr";
        if (v is "de" or "german" or "deutsch" or "德语") return "de";
        if (v is "ru" or "russian" or "русский" or "俄语") return "ru";
        if (v is "th" or "thai" or "ไทย" or "泰语") return "th";
        if (v is "vi" or "vietnamese" or "tiếng việt" or "越南语") return "vi";
        if (v is "id" or "indonesian" or "bahasa indonesia" or "印尼语" or "印度尼西亚语") return "id";
        return fallback;
    }

    public static string NormalizeMood(string? raw, string fallback = "auto")
    {
        string v = (raw ?? "").Trim().ToLowerInvariant();
        if (v.Length == 0 || v == "auto" || v == "随机" || v == "自动") return "auto";
        if (v is "zako" or "雑魚" or "杂鱼" or "弱") return "zako";
        if (v is "clumsy" or "doxy" or "ドジ" or "手笨" or "笨拙") return "clumsy";
        if (v is "slow" or "のろま" or "磨蹭" or "慢") return "slow";
        if (v is "lose" or "lost" or "負け" or "输了" or "失败") return "lose";
        if (v is "idle" or "wait" or "waiting" or "待機" or "还没到" or "等待") return "idle";
        if (v is "clingy" or "構って" or "黏人" or "求关注") return "clingy";
        if (v is "praise" or "tsundere" or "ツンデレ" or "夸奖" or "傲娇") return "praise";
        if (v is "gentle" or "soft" or "温柔" or "收住" or "安慰") return "gentle";
        return fallback;
    }
}
