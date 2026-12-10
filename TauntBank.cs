using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace presents.TeasePlay;

/// <summary>
/// 从 Resources/lines.json 加载静态台词库。纯只读，不写回资源目录。
/// 资源缺失时给出明确诊断，而不是静默变成空库。
/// </summary>
public sealed class TauntBank
{
    readonly List<TauntLine> lines = new();
    readonly Dictionary<string, TauntLine> byId = new(StringComparer.Ordinal);
    readonly List<string> warnings = new();

    public string SourcePath { get; private set; } = "";
    public string Version { get; private set; } = "";
    public IReadOnlyList<TauntLine> Lines => lines;
    public IReadOnlyList<string> Warnings => warnings;
    public bool Loaded { get; private set; }

    public static TauntBank Load(string pluginDirectory)
    {
        TauntBank bank = new();
        string path = Path.Combine(pluginDirectory, "Resources", "lines.json");
        bank.SourcePath = path;
        try
        {
            if (!File.Exists(path))
            {
                bank.warnings.Add("台词库文件不存在：" + path);
                return bank;
            }

            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
            JsonElement root = doc.RootElement;
            if (root.TryGetProperty("version", out JsonElement ver))
                bank.Version = ver.GetString() ?? "";

            if (!root.TryGetProperty("lines", out JsonElement arr) || arr.ValueKind != JsonValueKind.Array)
            {
                bank.warnings.Add("台词库缺少 lines 数组");
                return bank;
            }

            HashSet<string> ids = new(StringComparer.Ordinal);
            foreach (JsonElement item in arr.EnumerateArray())
            {
                TauntLine line = new()
                {
                    Id = Get(item, "id"),
                    Lang = Get(item, "lang"),
                    Category = Get(item, "category"),
                    Intensity = GetInt(item, "intensity", 2),
                    Text = Get(item, "text"),
                    Romaji = Get(item, "romaji"),
                    Meaning = Get(item, "meaning"),
                    Tone = Get(item, "tone")
                };
                string parsedPack = Get(item, "pack");
                string parsedPersona = Get(item, "persona");
                line.Pack = parsedPack.Length > 0 ? parsedPack : "banter";
                line.Persona = parsedPersona.Length > 0 ? parsedPersona : "neutral";

                if (line.Id.Length == 0 || line.Text.Length == 0)
                {
                    bank.warnings.Add("跳过空台词：" + line.Id);
                    continue;
                }
                if (!ids.Add(line.Id))
                {
                    bank.warnings.Add("重复台词 ID：" + line.Id);
                    continue;
                }
                if (!TauntVocabulary.Languages.Contains(line.Lang))
                    bank.warnings.Add("未知语言：" + line.Id + " / " + line.Lang);
                if (!TauntVocabulary.Moods.Contains(line.Category))
                    bank.warnings.Add("未知情绪：" + line.Id + " / " + line.Category);
                if (line.Intensity < 1 || line.Intensity > 5)
                    bank.warnings.Add("越界强度：" + line.Id + " / " + line.Intensity);

                bank.lines.Add(line);
                bank.byId[line.Id] = line;
            }
            bank.Loaded = bank.lines.Count > 0;
        }
        catch (Exception ex)
        {
            bank.warnings.Add("台词库加载失败：" + ex.Message);
        }
        return bank;
    }

    static string Get(JsonElement obj, string name)
        => obj.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() ?? "" : "";

    static int GetInt(JsonElement obj, string name, int fallback)
        => obj.TryGetProperty(name, out JsonElement v) && v.TryGetInt32(out int n) ? n : fallback;

    public TauntLine? Find(string id)
        => id.Length > 0 && byId.TryGetValue(id, out TauntLine? line) ? line : null;

    public List<TauntLine> Query(string? language = null, string? category = null, int? intensity = null,
        string? pack = null, bool excludeCatgirl = false)
    {
        IEnumerable<TauntLine> q = lines;
        if (!string.IsNullOrEmpty(language) && language != "auto" && language != "mix")
            q = q.Where(x => x.Lang == language);
        if (!string.IsNullOrEmpty(category) && category != "auto")
            q = q.Where(x => x.Category == category);
        if (intensity.HasValue && intensity.Value >= 1 && intensity.Value <= 5)
            q = q.Where(x => x.Intensity == intensity.Value);
        if (!string.IsNullOrEmpty(pack) && pack != "all")
            q = q.Where(x => x.Pack == pack);
        if (excludeCatgirl)
            q = q.Where(x => x.Persona != "catgirl");
        return q.ToList();
    }

    /// <summary>按语言 / 情绪 / 档位统计，供面板与 AI 工具使用。</summary>
    public Dictionary<string, object> Summary()
    {
        Dictionary<string, object> result = new()
        {
            ["version"] = Version,
            ["total"] = lines.Count,
            ["loaded"] = Loaded,
            ["warnings"] = warnings.Take(12).ToList()
        };

        Dictionary<string, int> byLang = new();
        Dictionary<string, int> byMood = new();
        Dictionary<string, int> byLevel = new();
        Dictionary<string, int> byPack = new();
        Dictionary<string, int> byPersona = new();
        Dictionary<string, int> grid = new();

        foreach (TauntLine line in lines)
        {
            byLang[line.Lang] = byLang.GetValueOrDefault(line.Lang) + 1;
            byMood[line.Category] = byMood.GetValueOrDefault(line.Category) + 1;
            string lv = line.Intensity.ToString();
            byLevel[lv] = byLevel.GetValueOrDefault(lv) + 1;
            byPack[line.Pack] = byPack.GetValueOrDefault(line.Pack) + 1;
            byPersona[line.Persona] = byPersona.GetValueOrDefault(line.Persona) + 1;
            string key = line.Lang + "/" + line.Category + "/" + lv;
            grid[key] = grid.GetValueOrDefault(key) + 1;
        }

        result["languages"] = byLang;
        result["moods"] = byMood;
        result["levels"] = byLevel;
        result["packs"] = byPack;
        result["persona"] = byPersona;
        result["grid"] = grid;
        return result;
    }
}
