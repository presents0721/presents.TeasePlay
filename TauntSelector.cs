using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace presents.TeasePlay;

/// <summary>
/// 台词选择器：情境推断、语言归一、加权随机、防连续重复、混合语言。
/// 进程内状态只有最近 ID 队列与计数，全部线程安全；不缓存任何 DI 对象。
/// </summary>
public sealed class TauntSelector
{
    readonly object gate = new();
    readonly LinkedList<string> recent = new();
    readonly Dictionary<string, int> langUsed = new(StringComparer.Ordinal);
    readonly Dictionary<string, int> moodUsed = new(StringComparer.Ordinal);
    readonly Dictionary<string, int> levelUsed = new(StringComparer.Ordinal);
    int totalUsed;
    int recentLimit = 12;

    public TauntSelector(int recentLimit = 12) => this.recentLimit = Math.Clamp(recentLimit, 1, 64);

    public void SetRecentLimit(int limit)
    {
        lock (gate)
        {
            recentLimit = Math.Clamp(limit, 1, 64);
            while (recent.Count > recentLimit) recent.RemoveLast();
        }
    }

    public IReadOnlyList<string> RecentIds
    {
        get { lock (gate) return recent.ToArray(); }
    }

    public int TotalUsed { get { lock (gate) return totalUsed; } }

    public Dictionary<string, object> StatsSnapshot()
    {
        lock (gate)
        {
            return new Dictionary<string, object>
            {
                ["total"] = totalUsed,
                ["recent"] = recent.ToArray(),
                ["languages"] = new Dictionary<string, int>(langUsed),
                ["moods"] = new Dictionary<string, int>(moodUsed),
                ["levels"] = new Dictionary<string, int>(levelUsed)
            };
        }
    }

    void Record(TauntLine line)
    {
        lock (gate)
        {
            recent.Remove(line.Id);
            recent.AddFirst(line.Id);
            while (recent.Count > recentLimit) recent.RemoveLast();
            langUsed[line.Lang] = langUsed.GetValueOrDefault(line.Lang) + 1;
            moodUsed[line.Category] = moodUsed.GetValueOrDefault(line.Category) + 1;
            string lv = line.Intensity.ToString();
            levelUsed[lv] = levelUsed.GetValueOrDefault(lv) + 1;
            totalUsed++;
        }
    }

    bool IsRecent(string id)
    {
        lock (gate) return recent.Contains(id);
    }

    static readonly Dictionary<string, int> MoodWeights = new(StringComparer.Ordinal)
    {
        ["zako"] = 26, ["clumsy"] = 16, ["slow"] = 14,
        ["lose"] = 14, ["idle"] = 12, ["clingy"] = 10, ["praise"] = 8
    };

    /// <summary>按权重抽一个情绪代码，只决定情绪，不越过语言/强度筛选。</summary>
    static string PickWeightedMood()
    {
        int sum = MoodWeights.Values.Sum();
        int roll = Random.Shared.Next(sum);
        foreach (KeyValuePair<string, int> pair in MoodWeights)
        {
            roll -= pair.Value;
            if (roll < 0) return pair.Key;
        }
        return "zako";
    }

    /// <summary>从用户消息里推断情绪；没有命中返回 auto。</summary>
    public static string InferMood(string? text)
    {
        string s = (text ?? "").ToLowerInvariant();
        if (s.Length == 0) return "auto";

        if (Has(s, "别骂", "不要骂", "停", "stop", "别逗", "不玩了", "难过", "伤心", "抱抱", "安慰", "sad", "hug"))
            return "gentle";
        if (Has(s, "输了", "输了！", "又输", "失败", "菜", "被虐", "连败", "lost", "lose", "losing", "败", "패배", "負け"))
            return "lose";
        if (Has(s, "手笨", "手残", "手滑", "搞砸", "弄错", "失误", "笨蛋", "clumsy", "doxy", "ドジ", "失误"))
            return "clumsy";
        if (Has(s, "磨蹭", "太慢", "慢死了", "快点", "等好久", "等到", "迟到", "slow", "late", "のろま", "待ち"))
            return "slow";
        if (Has(s, "还没到", "怎么还不", "出来", "在哪", "等你", "等等", "waiting", "where are you", "待機"))
            return "idle";
        if (Has(s, "夸", "表扬", "厉害", "好棒", "喜欢你", "想你", "黏", "陪我", "praise", "tsundere", "ツンデレ", "構って"))
            return "clingy";
        if (Has(s, "杂鱼", "嘲笑", "嘲讽", "弱", "菜鸡", "不行", "zako", "ざぁこ", "雑魚", "자코", "약해"))
            return "zako";
        return "auto";
    }

    static bool Has(string text, params string[] words)
    {
        foreach (string word in words)
            if (text.Contains(word, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>粗粒度语言识别：只在 auto 模式下使用。</summary>
    public static string DetectLanguage(string? text)
    {
        string s = text ?? "";
        if (Regex.IsMatch(s, "[\u3040-\u30ff]")) return "ja";
        if (Regex.IsMatch(s, "[\uac00-\ud7af]")) return "ko";
        if (Regex.IsMatch(s, "[\u0e00-\u0e7f]")) return "th";
        if (Regex.IsMatch(s, "[\u0400-\u04ff]")) return "ru";
        if (Regex.IsMatch(s, "[\u4e00-\u9fff]"))
        {
            // 常见繁体字粗判
            return Has(s, "這", "個", "東", "西", "說", "對", "時", "開", "關", "沒有", "這邊") ? "tw" : "zh";
        }
        if (Regex.IsMatch(s, "[a-zA-Z]")) return "en";
        return "";
    }

    TauntLine? ChooseFresh(List<TauntLine> pool, HashSet<string>? excludeIds = null)
    {
        if (pool.Count == 0) return null;
        List<TauntLine> notInThisCall = excludeIds == null
            ? pool : pool.Where(x => !excludeIds.Contains(x.Id)).ToList();
        List<TauntLine> fresh = notInThisCall.Where(x => !IsRecent(x.Id)).ToList();
        List<TauntLine> source = fresh.Count > 0 ? fresh
            : notInThisCall.Count > 0 ? notInThisCall : pool;
        return source[Random.Shared.Next(source.Count)];
    }

    /// <summary>主选择入口。consume=false 用于面板预览，不消耗防重复历史。</summary>
    public TauntLine? Select(
        TauntBank bank,
        string language,
        string mood,
        int intensity,
        string situation,
        TauntConfig config,
        bool consume = true,
        HashSet<string>? excludeIds = null)
    {
        if (!bank.Loaded || bank.Lines.Count == 0) return null;

        string resolvedMood = TauntVocabulary.NormalizeMood(mood, "auto");
        bool moodWasAuto = resolvedMood == "auto";
        if (resolvedMood == "auto" && config.EnableContextInference)
        {
            string guessed = InferMood(situation);
            if (guessed != "auto") resolvedMood = guessed;
        }
        // auto 只负责选一个情绪代码，语言与档位约束仍然生效。
        if (resolvedMood == "auto") resolvedMood = PickWeightedMood();

        string resolvedLang = TauntVocabulary.NormalizeLanguage(language, config.DefaultLanguage);
        if (resolvedLang == "auto")
        {
            string detected = DetectLanguage(situation);
            resolvedLang = detected.Length > 0 ? detected : config.DefaultLanguage;
        }
        if (resolvedLang == "mix") resolvedLang = TauntVocabulary.Languages[Random.Shared.Next(TauntVocabulary.Languages.Length)];

        int level = intensity >= 1 && intensity <= 5 ? intensity : config.DefaultIntensity;
        if (resolvedMood == "gentle") level = Math.Clamp(level, 1, 3);

        string configuredPack = TauntVocabulary.NormalizePack(config.VocabularyPack, "banter");
        string effectivePack = resolvedMood == "gentle" ? "gentle" : configuredPack;
        bool excludeCatgirl = config.PersonaMode != "catgirl";

        List<TauntLine> Q(string? l, string? m, int? lv)
            => bank.Query(l, m, lv, effectivePack, excludeCatgirl);

        List<TauntLine> exact = Q(resolvedLang, resolvedMood, level);
        TauntLine? chosen = ChooseFresh(exact, excludeIds);
        if (chosen != null) return Commit(chosen, consume);

        // 回退阶梯：情绪自动时优先守住语言+档位；情绪明确时优先守住语言+情绪。
        List<TauntLine> all = excludeCatgirl
            ? bank.Lines.Where(x => x.Persona != "catgirl").ToList()
            : bank.Lines.ToList();
        List<TauntLine>[] ladders = moodWasAuto
            ? new[]
            {
                Q(resolvedLang, null, level),
                Q(resolvedLang, resolvedMood, null),
                Q(resolvedLang, null, null),
                Q(null, resolvedMood, level),
                Q(null, null, level),
                all
            }
            : new[]
            {
                Q(resolvedLang, resolvedMood, null),
                Q(resolvedLang, null, level),
                Q(resolvedLang, null, null),
                Q(null, resolvedMood, level),
                Q(null, null, level),
                all
            };
        foreach (List<TauntLine> pool in ladders)
        {
            chosen = ChooseFresh(pool, excludeIds);
            if (chosen != null) return Commit(chosen, consume);
        }
        return null;
    }

    TauntLine Commit(TauntLine line, bool consume)
    {
        if (consume) Record(line);
        return line;
    }

    /// <summary>mix 模式：语言与顺序都均匀随机，每句尽量来自不同国家。</summary>
    public List<TauntLine> SelectMixed(
        TauntBank bank,
        int count,
        string mood,
        int intensity,
        string situation,
        TauntConfig config)
    {
        List<TauntLine> result = new();
        if (!bank.Loaded) return result;

        int wanted = Math.Clamp(count, 1, 1000);
        string[] languages = (string[])TauntVocabulary.Languages.Clone();
        for (int i = languages.Length - 1; i > 0; i--)
        {
            int j = Random.Shared.Next(i + 1);
            (languages[i], languages[j]) = (languages[j], languages[i]);
        }

        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (string lang in languages)
        {
            if (result.Count >= wanted) break;
            TauntLine? line = Select(bank, lang, mood, intensity, situation, config);
            if (line == null || line.Lang != lang || !seen.Add(line.Id)) continue;
            result.Add(line);
        }

        int guard = 0;
        while (result.Count < wanted && guard++ < wanted * 4)
        {
            TauntLine? line = Select(bank, "mix", mood, intensity, situation, config);
            if (line == null) break;
            if (!seen.Add(line.Id)) continue;
            result.Add(line);
        }
        return result;
    }
}
