using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Alife.Foundation;
using Alife.Framework;
using Alife.Function.FunctionCaller;
using Microsoft.Extensions.Logging;

namespace presents.TeasePlay;

[Module("挑逗玩闹",
    "人设通用的台词引擎：12 语种 / 8 情绪 / 5 档，中性吐槽为默认词包，雌小鬼为可选词包；情境识别、防重复、混合语言、定时与主动搭话联动、本地面板与 14 个 AI 工具。默认不主动开口。",
    null, typeof(TauntEditorUI), null, 60, "角色互动/台词")]
public sealed class TauntModule(
    XmlFunctionCaller functionCaller,
    ILogger<TauntModule> logger,
    Interactor<TauntModule> interactor,
    PluginSystem pluginSystem,
    ConfigurationSystem configurationSystem) : ChatBehaviour, IConfigurable<TauntConfig>
{
    public TauntConfig Configuration { get; set; } = new();

    const string PluginId = "presents.TeasePlay";
    const string SelfTag = "（我自己的小本子）";

    // 这些是我给自己的底线，不是在给谁下指令。
    const string TauntRules =
        "我只拿这些话逗着玩，不拿外貌、身形、家里、旧伤、偏见、暧昧和威胁开玩笑。" +
        "我也还是我，不会为了一句话忽然变成另一个人。对方要是说不想听了，我就这会收住，换回平常的语气。";

    static readonly JsonSerializerOptions WriteOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    TauntBank bank = new();
    TauntSelector selector = new();
    TauntServer? server;
    CancellationTokenSource loopCts = new();

    DateTime lastAutoAt = DateTime.MinValue;
    DateTime sessionStart = DateTime.Now;
    DateTime lastStopAt = DateTime.MinValue;
    int autoCount;
    bool paused;
    string lastUserText = "";
    string lastDelivery = "(暂无)";

    public static TauntModule? Active { get; private set; }
    public string PanelUrl => server?.BaseUrl ?? "(面板未启动)";
    public string QuickStatus => $"台词库 {bank.Lines.Count} 句 · 已用 {selector.TotalUsed} 句 · " +
                                 $"自动 {(Configuration.AutoTaunt ? "开启" : "关闭")} · 面板 {PanelUrl}";

    protected override Task OnAwake()
    {
        Active = this;
        sessionStart = DateTime.Now;

        try
        {
            string dir = pluginSystem.PluginContext.GetPluginDirectoryPath(PluginId);
            bank = TauntBank.Load(dir);
            selector = new TauntSelector(Configuration.RecentLimit);
            logger.LogInformation("台词引擎：加载台词 {Count} 句，警告 {Warn} 条",
                bank.Lines.Count, bank.Warnings.Count);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "台词引擎：台词库初始化失败");
        }

        try
        {
            string dir = pluginSystem.PluginContext.GetPluginDirectoryPath(PluginId);
            server = new TauntServer(Path.Combine(dir, "Resources"), Configuration.PanelPort)
            {
                ApiHandler = HandleApiAsync
            };
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "台词引擎：面板服务启动失败");
        }

        if (Configuration.EnableAiFunctions)
        {
            try
            {
                XmlHandler handler = new(this)
                {
                    Description = "我手边这些小工具：想逗一句就挑一句，想先看看就预览，想翻翻存货就查语录库；说话的语言、情绪、火候和句数我都能自己调，也能让它定时冒一句、说停就收住，面板就在那儿随时能打开。",
                    Explanation = "我一般在想逗逗对方、或者对方想换个语气的时候才会翻它们。对方说不想听了，我就自己收住。平时我把这些放在一边，不主动拿账本给别人看。"
                };
                functionCaller.RegisterHandler(handler, DocumentMode.Implicit, DestroyCancellationToken);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "台词引擎：注册函数失败");
            }
        }

        ChatBot.ChatSent += OnChatSent;
        loopCts = new CancellationTokenSource();
        _ = Task.Run(() => AutoLoop(loopCts.Token));

        return Task.CompletedTask;
    }

    protected override Task OnDestroy()
    {
        ChatBot.ChatSent -= OnChatSent;
        try { loopCts.Cancel(); } catch { }
        try { server?.Dispose(); } catch { }
        try { loopCts.Dispose(); } catch { }
        if (ReferenceEquals(Active, this)) Active = null;
        return Task.CompletedTask;
    }

    // ------------------------------------------------------------ 对话观察（只读）

    void OnChatSent(string message)
    {
        if (string.IsNullOrWhiteSpace(message)) return;

        // 工具 Poke / 系统推送也走 ChatSent：不能让插件自己的输出（例如「已暂停」）触发停止口令。
        try
        {
            string tag = ChatBot.PokeMessageTag ?? "";
            if (tag.Length > 0 && message.StartsWith(tag, StringComparison.Ordinal)) return;
        }
        catch { }
        if (message.StartsWith(SelfTag, StringComparison.Ordinal)) return;

        lastUserText = message;
        if (!IsStopWord(message)) return;
        if ((DateTime.Now - lastStopAt).TotalSeconds < 10) return;
        lastStopAt = DateTime.Now;
        paused = true;

        TauntLine? gentle = selector.Select(bank, "auto", "gentle", 1, message, Configuration, consume: false);
        if (gentle == null) return;
        _ = Task.Run(() =>
        {
            try { interactor.Poke(SelfTag + "好，我先不逗了。" + gentle.Text + (gentle.Meaning.Length > 0 ? "（" + gentle.Meaning + "）" : "")); }
            catch { }
        });
    }

    bool IsStopWord(string message)
    {
        foreach (string raw in (Configuration.StopWords ?? "").Split(new[] { ',', '，', '、' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string word = raw.Trim();
            if (word.Length > 0 && message.Contains(word, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    // ------------------------------------------------------------ 自动调度

    async Task AutoLoop(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try { await Task.Delay(TimeSpan.FromSeconds(15), token); }
            catch { break; }

            try
            {
                if (!Configuration.AutoTaunt || paused) continue;
                if (ChatBot.IsChatOccupied) continue;

                DateTime now = DateTime.Now;
                if (InQuietHours(now, Configuration.QuietHours)) continue;
                if (Configuration.FollowHostProactive && !HostProactiveAllowed()) continue;
                if (autoCount >= Math.Clamp(Configuration.AutoMaxPerSession, 1, 50)) continue;

                int interval = EffectiveIntervalMinutes();
                if (now - lastAutoAt < TimeSpan.FromMinutes(interval)) continue;

                TauntLine? line = selector.Select(bank,
                    Configuration.DefaultLanguage, Configuration.AutoMood,
                    Configuration.DefaultIntensity, lastUserText, Configuration);
                if (line == null) continue;

                lastAutoAt = now;
                autoCount++;
                string prompt = BuildPrompt(new List<TauntLine> { line }, "定时自动");
                lastDelivery = Describe(line);

                if (Configuration.ProactiveDelivery == "separate")
                    interactor.Chat(prompt);
                else
                    interactor.Poke(prompt);

                SaveStats();
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "台词引擎：自动调度跳过一轮");
            }
        }
    }

    int EffectiveIntervalMinutes()
    {
        int configured = Configuration.AutoIntervalMinutes;
        if (configured <= 0 && Configuration.FollowHostProactive)
        {
            int host = ReadHostIntervalMinutes();
            configured = host > 0 ? host : 5;
        }
        return Math.Clamp(configured <= 0 ? 5 : configured, 5, 180);
    }

    /// <summary>只读探测 Nexus.Life 的主动搭话开关；没有该插件时视为不冲突。</summary>
    bool HostProactiveAllowed()
    {
        string? path = FindHostConfigPath();
        if (path == null || !File.Exists(path)) return true;
        try
        {
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.TryGetProperty("EnableProactive", out JsonElement v) &&
                v.ValueKind == JsonValueKind.False) return false;
            if (doc.RootElement.TryGetProperty("QuietHours", out JsonElement q) &&
                q.ValueKind == JsonValueKind.String &&
                InQuietHours(DateTime.Now, q.GetString() ?? "")) return false;
        }
        catch { }
        return true;
    }

    int ReadHostIntervalMinutes()
    {
        string? path = FindHostConfigPath();
        if (path == null || !File.Exists(path)) return 5;
        try
        {
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.TryGetProperty("ProactiveCooldownMinutes", out JsonElement a) && a.TryGetInt32(out int m1))
                return m1;
            if (doc.RootElement.TryGetProperty("ProactiveMinSilenceMinutes", out JsonElement b) && b.TryGetInt32(out int m2))
                return m2;
        }
        catch { }
        return 5;
    }

    string? FindHostConfigPath()
    {
        try
        {
            string storage = AlifePath.StorageFolderPath;
            string role = Character?.StorageKey ?? "";
            if (role.Length > 0)
            {
                string rolePath = Path.Combine(storage, role, "Configuration", "Nexus.Life.NexusLifeModule.json");
                if (File.Exists(rolePath)) return rolePath;
            }
            string global = Path.Combine(storage, "Configuration", "Nexus.Life.NexusLifeModule.json");
            return File.Exists(global) ? global : null;
        }
        catch { return null; }
    }

    public static bool InQuietHours(DateTime now, string spec)
    {
        if (string.IsNullOrWhiteSpace(spec)) return false;
        string[] parts = spec.Split('-');
        if (parts.Length != 2) return false;
        if (!TryParseTime(parts[0], out int sh) || !TryParseTime(parts[1], out int eh)) return false;

        int cur = now.Hour * 60 + now.Minute;
        if (sh <= eh) return cur >= sh && cur < eh;
        return cur >= sh || cur < eh; // 跨午夜
    }

    static bool TryParseTime(string text, out int minutes)
    {
        minutes = 0;
        string[] p = text.Trim().Split(':');
        return p.Length == 2 && int.TryParse(p[0], out int h) && int.TryParse(p[1], out int m) &&
               h >= 0 && h <= 23 && m >= 0 && m <= 59 && (minutes = h * 60 + m) >= 0;
    }

    // ------------------------------------------------------------ 台词与提示词

    List<TauntLine> PickLines(string language, string mood, int intensity, string situation, int count)
    {
        int wanted = count > 0 ? Math.Clamp(count, 1, 1000) :
            (Configuration.MultiLine ? Math.Clamp(Configuration.TauntCount, 1, 1000) : 1);

        string lang = TauntVocabulary.NormalizeLanguage(language, Configuration.DefaultLanguage);
        string resolvedMood = TauntVocabulary.NormalizeMood(mood, Configuration.DefaultMood);
        int level = intensity >= 1 && intensity <= 5 ? intensity : Configuration.DefaultIntensity;

        List<TauntLine> result = new();
        HashSet<string> usedThisCall = new(StringComparer.Ordinal);
        if (lang == "mix")
        {
            result.AddRange(selector.SelectMixed(bank, wanted, resolvedMood, level, situation, Configuration));
        }
        else
        {
            // 固定语言的多句模式：逐句重抽，并同时避开最近窗口与本次已选，避免一次交付内重复。
            for (int i = 0; i < wanted; i++)
            {
                TauntLine? one = selector.Select(bank, lang, resolvedMood, level, situation,
                    Configuration, true, usedThisCall);
                if (one == null) break;
                usedThisCall.Add(one.Id);
                result.Add(one);
            }
        }

        if (result.Count > 0)
        {
            lastDelivery = string.Join(" | ", result.Take(3).Select(Describe));
            SaveStats();
        }
        return result;
    }

    string BuildPrompt(List<TauntLine> lines, string channel)
    {
        if (lines.Count == 0) return SelfTag + "我翻了翻台词库，这会儿一句合适的都没有。";

        TauntLine first = lines[0];
        string lang = first.Lang;
        string strength = Configuration.OutputStrength.ToString();
        string master = string.IsNullOrWhiteSpace(Configuration.MasterLabel) ? "对方" : Configuration.MasterLabel.Trim();
        string packName = first.Pack == "zako" ? "雌小鬼" : first.Pack == "gentle" ? "温柔收住" : "通用吐槽";

        System.Text.StringBuilder sb = new();
        sb.AppendLine(SelfTag + "我刚好想逗几句，句子已经挑好了，留着这会儿用。");
        sb.AppendLine($"这些是我自己心里琢磨的：{lines.Count} 句，走的是{packName}的路子，" +
                      $"火候 {first.Intensity}/5（{TauntVocabulary.IntensityName(first.Intensity)}），我打算说到 {strength}% 的劲头。");
        string langLabel = TauntVocabulary.LanguageNative(lang) == TauntVocabulary.LanguageName(lang)
            ? TauntVocabulary.LanguageName(lang)
            : TauntVocabulary.LanguageNative(lang) + "（" + TauntVocabulary.LanguageName(lang) + "）";
        sb.AppendLine($"我想先用 {langLabel} 开口，这样才顺口。");
        if (Configuration.OutputStrength >= 100)
            sb.AppendLine("今天我劲头挺足，这几句我会说得更有味道，一句也舍不得落下。");
        if (string.IsNullOrWhiteSpace(Configuration.PersonaLabel))
            sb.AppendLine("我照自己平常的样子说就好，称呼和口癖都是我的。" +
                          (master == "对方" ? "" : $"我嘴里的「{master}」就是眼前这个人。"));
        else
            sb.AppendLine($"这会儿我想自称「{Configuration.PersonaLabel.Trim()}」。" +
                          (master == "对方" ? "" : $"我嘴里的「{master}」就是眼前这个人。"));
        sb.AppendLine(TauntRules);
        sb.AppendLine("我挑好的是这些：");

        int shown = Math.Min(lines.Count, 30);
        for (int i = 0; i < shown; i++)
        {
            TauntLine line = lines[i];
            sb.Append($"{i + 1}. [{TauntVocabulary.LanguageName(line.Lang)}/{TauntVocabulary.CategoryName(line.Category)}/L{line.Intensity}] 「{line.Text}」");
            if (Configuration.IncludeRomaji && line.Romaji.Length > 0) sb.Append($" ({line.Romaji})");
            if (Configuration.IncludeTranslation && line.Meaning.Length > 0) sb.Append($" —— 中文：{line.Meaning}");
            if (line.Tone.Length > 0) sb.Append($" —— 语气：{line.Tone}");
            sb.AppendLine();
        }
        if (lines.Count > shown) sb.AppendLine($"…我心里还有 {lines.Count - shown} 句，会照着同样的路子接着说完。");

        return sb.ToString();
    }

    static string Describe(TauntLine line)
        => $"{line.Id}[{line.Lang}/{line.Category}/L{line.Intensity}]「{line.Text}」";

    string PayloadText(TauntLine line)
    {
        Dictionary<string, string> p = line.ToPayload(Configuration.IncludeRomaji, Configuration.IncludeTranslation);
        return string.Join(" · ", p.Select(x => x.Key + "=" + x.Value));
    }

    void SaveStats()
    {
        if (!Configuration.EnableStats) return;
        try
        {
            string dir = Path.Combine(AlifePath.StorageFolderPath, "TeasePlay");
            Directory.CreateDirectory(dir);
            Dictionary<string, object> payload = new()
            {
                ["savedAt"] = DateTime.Now.ToString("o"),
                ["sessionStart"] = sessionStart.ToString("o"),
                ["autoCount"] = autoCount,
                ["paused"] = paused,
                ["lastDelivery"] = lastDelivery,
                ["bankVersion"] = bank.Version,
                ["selector"] = selector.StatsSnapshot()
            };
            File.WriteAllText(Path.Combine(dir, "stats.json"),
                JsonSerializer.Serialize(payload, WriteOptions));
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "台词引擎：统计落盘失败");
        }
    }

    void PersistConfig()
    {
        try { configurationSystem.SetConfiguration(GetType(), Configuration, Character?.StorageKey ?? ""); }
        catch (Exception ex) { logger.LogWarning(ex, "台词引擎：配置落盘失败"); }
    }

    public void OpenPanel()
    {
        try { _ = AlifeRuntimeCompat.OpenUrlAsync(PanelUrl); }
        catch (Exception ex) { logger.LogWarning(ex, "台词引擎：打开面板失败"); }
    }

    // ------------------------------------------------------------ 面板 API

    async Task<string> HandleApiAsync(string path, string query, string body)
    {
        Dictionary<string, string> q = ParseQuery(query);
        string p = path.ToLowerInvariant();

        if (p == "/api/state")
        {
            Dictionary<string, object> state = new()
            {
                ["ok"] = true,
                ["panel"] = PanelUrl,
                ["config"] = Configuration,
                ["bank"] = bank.Summary(),
                ["selector"] = selector.StatsSnapshot(),
                ["paused"] = paused,
                ["autoCount"] = autoCount,
                ["sessionStart"] = sessionStart.ToString("o"),
                ["lastDelivery"] = lastDelivery,
                ["hostProactive"] = Configuration.FollowHostProactive ? HostProactiveAllowed() : true,
                ["hostInterval"] = EffectiveIntervalMinutes(),
                ["quietNow"] = InQuietHours(DateTime.Now, Configuration.QuietHours)
            };
            return Json(state);
        }

        if (p == "/api/preview")
        {
            TauntLine? line = selector.Select(bank,
                q.GetValueOrDefault("lang", Configuration.DefaultLanguage),
                q.GetValueOrDefault("mood", Configuration.DefaultMood),
                ParseInt(q.GetValueOrDefault("level", "0"), 0),
                q.GetValueOrDefault("situation", ""),
                Configuration, consume: false);
            return line == null
                ? "{\"ok\":false,\"error\":\"没有匹配的台词\"}"
                : Json(new { ok = true, line = line, payload = line.ToPayload(true, true) });
        }

        if (p == "/api/pick")
        {
            List<TauntLine> lines = PickLines(
                q.GetValueOrDefault("lang", "auto"),
                q.GetValueOrDefault("mood", "auto"),
                ParseInt(q.GetValueOrDefault("level", "0"), 0),
                q.GetValueOrDefault("situation", ""),
                ParseInt(q.GetValueOrDefault("count", "1"), 1));
            return Json(new { ok = lines.Count > 0, count = lines.Count, lines, prompt = BuildPrompt(lines, "面板调试") });
        }

        if (p == "/api/library")
        {
            List<TauntLine> found = bank.Query(
                q.GetValueOrDefault("lang", ""),
                q.GetValueOrDefault("mood", ""),
                ParseInt(q.GetValueOrDefault("level", "0"), 0) is int lv && lv >= 1 && lv <= 5 ? lv : null,
                q.GetValueOrDefault("pack", Configuration.VocabularyPack),
                Configuration.PersonaMode != "catgirl");
            int cap = Math.Clamp(ParseInt(q.GetValueOrDefault("limit", "50"), 50), 1, 500);
            return Json(new { ok = true, total = found.Count, shown = Math.Min(cap, found.Count), lines = found.Take(cap).ToList() });
        }

        if (p == "/api/set")
        {
            string key = q.GetValueOrDefault("key", "");
            string value = q.GetValueOrDefault("value", "");
            bool ok = ApplySetting(key, value);
            if (ok) PersistConfig();
            return Json(new { ok, key, value });
        }

        if (p == "/api/reloadbank")
        {
            try
            {
                string dir = pluginSystem.PluginContext.GetPluginDirectoryPath(PluginId);
                bank = TauntBank.Load(dir);
                return Json(new { ok = bank.Loaded, total = bank.Lines.Count, warnings = bank.Warnings.Take(10).ToList() });
            }
            catch (Exception ex) { return Json(new { ok = false, error = ex.Message }); }
        }

        if (p == "/api/open") { OpenPanel(); return "{\"ok\":true}"; }
        if (p == "/api/stop") { paused = true; Configuration.AutoTaunt = false; PersistConfig(); return "{\"ok\":true}"; }

        // 手动走一次自动链路：用于验证投递/提示词，不受免打扰与间隔约束（仍不绕过用户喊停）。
        if (p == "/api/tick")
        {
            if (paused) return "{\"ok\":false,\"error\":\"用户已喊停，不能强制投递\"}";
            TauntLine? forced = selector.Select(bank, q.GetValueOrDefault("lang", Configuration.DefaultLanguage),
                q.GetValueOrDefault("mood", Configuration.AutoMood),
                ParseInt(q.GetValueOrDefault("level", "0"), 0),
                q.GetValueOrDefault("situation", lastUserText), Configuration);
            if (forced == null) return "{\"ok\":false,\"error\":\"没有匹配的台词\"}";
            lastAutoAt = DateTime.Now;
            autoCount++;
            lastDelivery = Describe(forced);
            string prompt = BuildPrompt(new List<TauntLine> { forced }, "手动触发自动");
            interactor.Poke(prompt);
            SaveStats();
            return Json(new { ok = true, line = forced, prompt = prompt, autoCount = autoCount });
        }

        await Task.CompletedTask;
        return "{\"ok\":false,\"error\":\"未知接口\"}";
    }

    bool ApplySetting(string key, string value)
    {
        switch (key.ToLowerInvariant())
        {
            case "pack": Configuration.VocabularyPack = TauntVocabulary.NormalizePack(value, "banter"); return true;
            case "persona": Configuration.PersonaMode = value == "catgirl" ? "catgirl" : "neutral"; return true;
            case "label": Configuration.PersonaLabel = value ?? ""; return true;
            case "master": Configuration.MasterLabel = value ?? ""; return true;
            case "language": Configuration.DefaultLanguage = TauntVocabulary.NormalizeLanguage(value, "ja"); return true;
            case "mood": Configuration.DefaultMood = TauntVocabulary.NormalizeMood(value, "auto"); return true;
            case "level": Configuration.DefaultIntensity = Math.Clamp(ParseInt(value, 2), 1, 5); return true;
            case "strength": Configuration.OutputStrength = Math.Clamp(ParseInt(value, 100), 0, 100); return true;
            case "count": Configuration.TauntCount = Math.Clamp(ParseInt(value, 1), 1, 1000); return true;
            case "multiline": Configuration.MultiLine = ParseBool(value, Configuration.MultiLine); return true;
            case "auto": Configuration.AutoTaunt = ParseBool(value, Configuration.AutoTaunt); return true;
            case "interval": Configuration.AutoIntervalMinutes = Math.Clamp(ParseInt(value, 0), 0, 180); return true;
            case "quiet": Configuration.QuietHours = value; return true;
            case "delivery": Configuration.ProactiveDelivery = value == "separate" ? "separate" : "join"; return true;
            default: return false;
        }
    }

    static Dictionary<string, string> ParseQuery(string query)
    {
        Dictionary<string, string> result = new(StringComparer.OrdinalIgnoreCase);
        foreach (string pair in (query ?? "").Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int at = pair.IndexOf('=');
            string key = at < 0 ? pair : pair[..at];
            string val = at < 0 ? "" : pair[(at + 1)..];
            try { result[Uri.UnescapeDataString(key)] = Uri.UnescapeDataString(val.Replace("+", " ")); }
            catch { result[key] = val; }
        }
        return result;
    }

    static int ParseInt(string text, int fallback) => int.TryParse(text, out int n) ? n : fallback;

    static bool ParseBool(string text, bool fallback)
        => text switch { "1" => true, "0" => false, _ => bool.TryParse(text, out bool b) ? b : fallback };

    static string Json(object value) => JsonSerializer.Serialize(value, WriteOptions);

    // ------------------------------------------------------------ AI 工具

    [XmlFunction(FunctionMode.OneShot, "tauntnow")]
    [Description("我想这会儿就说一句（或几句）玩闹的话，用它把句子挑出来。")]
    public void TauntNow(
        [Description("我想用的语言：auto/ja/zh/tw/en/ko/es/fr/de/ru/th/vi/id/mix")] string language = "auto",
        [Description("我想用的情绪：auto/zako/clumsy/slow/lose/idle/clingy/praise/gentle")] string mood = "auto",
        [Description("我想要的火候 1-5，填 0 就照我平常的来")] int intensity = 0,
        [Description("我眼下碰上的事，好让我自己挑个合适的情绪")] string situation = "",
        [Description("我想一句说几句，填 0 就照我平常的习惯")] int count = 0)
    {
        List<TauntLine> lines = PickLines(language, mood, intensity, situation, count);
        interactor.Poke(BuildPrompt(lines, "对话内取句"));
    }

    [XmlFunction(FunctionMode.OneShot, "tauntspeak")]
    [Description("我想自己另起一轮，单独说一句逗人的话。已经你一言我一语的时候我就先不这么做了。")]
    public void TauntSpeak(
        [Description("我想用的语言，auto 就照我平常的")] string language = "auto",
        [Description("我想用的情绪，auto 就随我当时心情")] string mood = "auto",
        [Description("我想要的火候 1-5，0 照旧")] int intensity = 0)
    {
        List<TauntLine> lines = PickLines(language, mood, intensity, lastUserText, 1);
        interactor.Chat(BuildPrompt(lines, "主动单独说"));
    }

    [XmlFunction(FunctionMode.OneShot, "tauntpreview")]
    [Description("我想先自己看一句，过过目就好，还不太想说出口。")]
    public void TauntPreview(
        [Description("我想看哪种语言")] string language = "auto",
        [Description("我想看哪种情绪")] string mood = "auto",
        [Description("我想看的火候 1-5，0 照旧")] int intensity = 0)
    {
        TauntLine? line = selector.Select(bank, language, mood, intensity, lastUserText, Configuration, consume: false);
        interactor.Poke(line == null
            ? SelfTag + "我翻了一圈，没找着合适的。"
            : SelfTag + "我先看过一句：" + PayloadText(line));
    }

    [XmlFunction(FunctionMode.OneShot, "tauntlibrary")]
    [Description("我想翻翻自己的台词存货，看看都攒了些什么、各有多少。")]
    public void TauntLibrary(
        [Description("我只想看某种语言，留空就都看")] string language = "",
        [Description("我只想看某种情绪，留空就都看")] string mood = "")
    {
        Dictionary<string, object> sum = bank.Summary();
        List<TauntLine> examples = bank.Query(
            language.Length > 0 ? TauntVocabulary.NormalizeLanguage(language, "") : null,
            mood.Length > 0 ? TauntVocabulary.NormalizeMood(mood, "") : null).Take(4).ToList();

        string text = SelfTag + $"我数了数自己的存货：v{bank.Version}，一共 {bank.Lines.Count} 句" +
                      (bank.Loaded ? "，都好好收着。" : "，好像没加载齐全。") + "\n" +
                      $"眼下走的是{Configuration.VocabularyPack}的路子，人设是 {Configuration.PersonaMode}。\n" +
                      "词包分布：" + Json(sum.GetValueOrDefault("packs", new Dictionary<string, int>())) + "\n" +
                      "语言分布：" + Json(sum.GetValueOrDefault("languages", new Dictionary<string, int>())) + "\n" +
                      "随手翻到的几句：" + string.Join("\n", examples.Select(Describe));
        if (bank.Warnings.Count > 0) text += "\n有几处不太对劲：" + string.Join("；", bank.Warnings.Take(4));
        interactor.Poke(text);
    }

    [XmlFunction(FunctionMode.OneShot, "tauntstatus")]
    [Description("我想回想一下自己现在给自己定的那些小规矩，还有最近说过哪些。")]
    public void TauntStatus()
    {
        string text = SelfTag + "我现在给自己定的是：\n" +
                      $"词包 {Configuration.VocabularyPack}，人设 {Configuration.PersonaMode}，" +
                      $"自称{(Configuration.PersonaLabel.Length > 0 ? "「" + Configuration.PersonaLabel + "」" : "随我自己")}。\n" +
                      $"开口爱用 {Configuration.DefaultLanguage}，情绪 {Configuration.DefaultMood}，" +
                      $"火候 {Configuration.DefaultIntensity}，劲头 {Configuration.OutputStrength}%，" +
                      $"一次说 {Configuration.TauntCount} 句（多句={Configuration.MultiLine}）。\n" +
                      $"定时逗人={Configuration.AutoTaunt}，这会收住了吗={paused}，" +
                      $"本轮已自动 {autoCount}/{Configuration.AutoMaxPerSession} 次，" +
                      $"间隔 {EffectiveIntervalMinutes()} 分，免打扰 {Configuration.QuietHours}。\n" +
                      $"我一共说过 {selector.TotalUsed} 句，最近是 {string.Join(",", selector.RecentIds.Take(6))}。\n" +
                      $"上一回递出去的是 {lastDelivery}，面板在 {PanelUrl}";
        interactor.Poke(text);
    }

    [XmlFunction(FunctionMode.OneShot, "tauntsetlang")]
    [Description("我想换个语言开口。mix 是几种语言掺着来，选定一种以后我就认准它，不再悄悄换回去。")]
    public void TauntSetLang([Description("我想用的语言代码，或者 mix")] string language)
    {
        Configuration.DefaultLanguage = TauntVocabulary.NormalizeLanguage(language, "ja");
        PersistConfig();
        interactor.Poke(SelfTag + "我把开口的语言换成" + TauntVocabulary.LanguageName(Configuration.DefaultLanguage) +
                        $"（{Configuration.DefaultLanguage}）了。");
    }

    [XmlFunction(FunctionMode.OneShot, "tauntsetstyle")]
    [Description("我想换换说话的路子和自称。词包有 banter(通用吐槽)/zako(雌小鬼)/gentle/all，人设可以 neutral(通用) 或 catgirl；自称留空就随我自己。")]
    public void TauntSetStyle(
        [Description("我想走哪条路子：banter/zako/gentle/all")] string pack = "banter",
        [Description("我想用哪种人设：neutral 或 catgirl")] string persona = "neutral",
        [Description("我想怎么称呼自己，留空就随我自己")] string label = "")
    {
        Configuration.VocabularyPack = TauntVocabulary.NormalizePack(pack, "banter");
        Configuration.PersonaMode = persona == "catgirl" ? "catgirl" : "neutral";
        Configuration.PersonaLabel = label ?? "";
        PersistConfig();
        interactor.Poke(SelfTag + $"我换了路子：词包 {Configuration.VocabularyPack}，人设 {Configuration.PersonaMode}，" +
                        $"自称{(Configuration.PersonaLabel.Length > 0 ? "「" + Configuration.PersonaLabel + "」" : "随我自己")}。");
    }

    [XmlFunction(FunctionMode.OneShot, "tauntsetmood")]
    [Description("我想换个情绪来说。可选 auto/zako/clumsy/slow/lose/idle/clingy/praise/gentle。")]
    public void TauntSetMood([Description("我想用的情绪代码")] string mood)
    {
        Configuration.DefaultMood = TauntVocabulary.NormalizeMood(mood, "auto");
        PersistConfig();
        interactor.Poke(SelfTag + "我把情绪换成" + TauntVocabulary.CategoryName(Configuration.DefaultMood) + "了。");
    }

    [XmlFunction(FunctionMode.OneShot, "tauntsetlevel")]
    [Description("我想调调逗人的火候，1 到 5 之间。")]
    public void TauntSetLevel([Description("我想要的火候 1-5")] int level)
    {
        Configuration.DefaultIntensity = Math.Clamp(level, 1, 5);
        PersistConfig();
        interactor.Poke(SelfTag + $"火候我调到 {Configuration.DefaultIntensity} 了：{TauntVocabulary.IntensityName(Configuration.DefaultIntensity)}。");
    }

    [XmlFunction(FunctionMode.OneShot, "tauntsetcount")]
    [Description("我想一次多说几句，1 到 1000 都行。多于一句我就连着说。")]
    public void TauntSetCount([Description("我想一次说几句")] int count)
    {
        Configuration.TauntCount = Math.Clamp(count, 1, 1000);
        Configuration.MultiLine = Configuration.TauntCount > 1;
        PersistConfig();
        interactor.Poke(SelfTag + $"我想一次说 {Configuration.TauntCount} 句了，多句{(Configuration.MultiLine ? "开着" : "关着")}。");
    }

    [XmlFunction(FunctionMode.OneShot, "tauntauto")]
    [Description("我想让它自己定时冒一句，或者不想让它再自动了。免打扰、次数上限和对方的主动开关我也都记着。")]
    public void TauntAuto(
        [Description("我想开着还是关掉：true 开，false 关")] bool enable,
        [Description("我想隔多久来一句，0 就跟着对方的节奏")] int minutes = 0)
    {
        Configuration.AutoTaunt = enable;
        Configuration.AutoIntervalMinutes = Math.Clamp(minutes, 0, 180);
        if (enable)
        {
            paused = false;
            lastAutoAt = DateTime.Now;
            autoCount = 0;
            sessionStart = DateTime.Now;
        }
        PersistConfig();
        interactor.Poke(SelfTag + $"定时逗人这件事我{(enable ? "开着" : "关了")}，间隔 {EffectiveIntervalMinutes()} 分钟。");
    }

    [XmlFunction(FunctionMode.OneShot, "tauntstop")]
    [Description("我不逗了，想马上收住，换回平常的语气。对方说不想听的时候我也这么做。")]
    public void TauntStop()
    {
        paused = true;
        Configuration.AutoTaunt = false;
        PersistConfig();
        TauntLine? gentle = selector.Select(bank, "auto", "gentle", 1, "", Configuration, consume: false);
        interactor.Poke(SelfTag + "好，我收住了，不逗了。" +
                        (gentle == null ? "" : gentle.Text + (gentle.Meaning.Length > 0 ? "（" + gentle.Meaning + "）" : "")));
    }

    [XmlFunction(FunctionMode.OneShot, "tauntpanel")]
    [Description("我想去面板那边看看、调调，地址我记着。")]
    public void TauntPanel()
    {
        OpenPanel();
        interactor.Poke(SelfTag + "我把面板翻出来了： " + PanelUrl);
    }

    [XmlFunction(FunctionMode.OneShot, "tauntcheck")]
    [Description("我想确认一下自己的台词存货还齐不齐整，有没有缺漏。")]
    public void TauntCheck()
    {
        Dictionary<string, object> sum = bank.Summary();
        Dictionary<string, int> langs = sum.GetValueOrDefault("languages", new Dictionary<string, int>()) as Dictionary<string, int> ?? new();
        int missing = TauntVocabulary.Languages.Count(code => !langs.ContainsKey(code));
        string text = SelfTag + $"我数了数：一共 {bank.Lines.Count} 句，" +
                      (bank.Loaded ? "都好好收着。" : "好像没加载齐全。") +
                      $"缺了 {missing} 种语言，眼下 {langs.Count} 种，版本 {bank.Version}；不对劲的地方有 {bank.Warnings.Count} 处。\n" +
                      "各语言是：" + Json(langs) + "\n" +
                      (bank.Warnings.Count > 0 ? "有几处我不太放心：" + string.Join("；", bank.Warnings.Take(5)) : "挺齐整的，我没看出问题。");
        interactor.Poke(text);
    }
}
