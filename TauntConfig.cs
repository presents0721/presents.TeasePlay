using System.ComponentModel;

namespace presents.TeasePlay;

/// <summary>
/// 猫娘嘲讽·杂鱼的全部可调参数。
/// 所有字段均为简单类型，ConfigVault / 默认表单 UI 可直接读写；
/// 默认不主动嘲讽、不写提示词、不修改其他插件状态。
/// </summary>
public sealed class TauntConfig
{
    [DisplayName("词库风格")]
    [Description("banter=通用吐槽（默认，任何人设可用）；zako=雌小鬼词包；gentle=只温柔收住；all=全部。")]
    public string VocabularyPack { get; set; } = "banter";

    [DisplayName("人设模式")]
    [Description("neutral=过滤猫娘专属台词，适合任意角色；catgirl=允许猫娘/雌小鬼台词。")]
    public string PersonaMode { get; set; } = "neutral";

    [DisplayName("角色自称/称呼")]
    [Description("交付提示词里角色的自称；留空则不特别指定，让角色按自己的人设说话。")]
    public string PersonaLabel { get; set; } = "";

    [DisplayName("默认语言")]
    [Description("auto 跟随情境；mix 为多语混合；其余为固定语种（ja/zh/tw/en/ko/es/fr/de/ru/th/vi/id）。选具体语言时绝不回退到日语。")]
    public string DefaultLanguage { get; set; } = "ja";

    [DisplayName("默认情绪")]
    [Description("auto 根据对方这句话自动推断；也可固定 zako/clumsy/slow/lose/idle/clingy/praise/gentle（gentle 为温柔收住）。")]
    public string DefaultMood { get; set; } = "auto";

    [DisplayName("默认强度 1-5")]
    [Description("1 轻轻调侃 → 5 玩闹到顶。只会玩闹，不会真的伤人。")]
    public int DefaultIntensity { get; set; } = 2;

    [DisplayName("输出强度 0-100%")]
    [Description("写进交付提示词：越低越像普通吐槽，100% 拉满时提示词要求双倍发挥。")]
    public int OutputStrength { get; set; } = 100;

    [DisplayName("启用多句")]
    [Description("关闭时永远只说一句；开启后按下面的句数输出。")]
    public bool MultiLine { get; set; } = false;

    [DisplayName("每次句数")]
    [Description("1-1000，随便填；超过台词库容量会自动循环。混合语言时每句一个国家。")]
    public int TauntCount { get; set; } = 1;

    [DisplayName("开启定时自动嘲讽")]
    [Description("默认关闭。开启后仍受间隔、次数上限、免打扰与宿主主动开关约束。")]
    public bool AutoTaunt { get; set; } = false;

    [DisplayName("自动间隔（分钟）")]
    [Description("0 = 跟随宿主主动搭话间隔（最低 5 分钟）；否则 5-180。")]
    public int AutoIntervalMinutes { get; set; } = 0;

    [DisplayName("每次会话上限")]
    [Description("自动嘲讽在一个会话里最多发生几次，1-50。")]
    public int AutoMaxPerSession { get; set; } = 8;

    [DisplayName("自动模式偏好情绪")]
    [Description("auto 为按情境推断；也可固定某个情绪。")]
    public string AutoMood { get; set; } = "auto";

    [DisplayName("免打扰时段")]
    [Description("格式 HH:MM-HH:MM，支持跨午夜；空字符串表示不限制。")]
    public string QuietHours { get; set; } = "23:00-08:00";

    [DisplayName("跟随宿主主动开关")]
    [Description("开启时读取 Nexus.Life 的 EnableProactive / QuietHours：宿主关闭主动搭话时本插件绝不自动开口。")]
    public bool FollowHostProactive { get; set; } = true;

    [DisplayName("主动投递方式")]
    [Description("join = 把台词融进宿主下一轮主动搭话（不另起一轮）；separate = 立刻单独发起一轮。")]
    public string ProactiveDelivery { get; set; } = "join";

    [DisplayName("提示词带罗马音")]
    [Description("日语台词附带读音，避免模型念错。")]
    public bool IncludeRomaji { get; set; } = true;

    [DisplayName("提示词带中文释义")]
    [Description("附带中文意思，方便非日语模型准确表达语气。")]
    public bool IncludeTranslation { get; set; } = true;

    [DisplayName("启用 AI 工具集")]
    [Description("向角色注册 taunt* 系列函数。关闭后仅保留本地面板与定时功能。")]
    public bool EnableAiFunctions { get; set; } = true;

    [DisplayName("启用情境识别")]
    [Description("只读观察用户消息关键词（输了/等太久/手笨…）来自动选情绪，不修改用户消息、不注入提示词。")]
    public bool EnableContextInference { get; set; } = true;

    [DisplayName("停止口令")]
    [Description("逗号分隔。用户说出任一口令即暂停本会话自动嘲讽，并切到温柔语气。")]
    public string StopWords { get; set; } = "别骂了,别嘲讽了,不要嘲讽,停止嘲讽,停一停,别逗我了,stop";

    [DisplayName("防重复窗口")]
    [Description("最近多少句不重复，1-64。")]
    public int RecentLimit { get; set; } = 12;

    [DisplayName("面板端口 0=随机")]
    [Description("本地只读面板；0 表示随机端口，地址会写入 %TEMP%/alife-teaseplay.port。")]
    public int PanelPort { get; set; } = 0;

    [DisplayName("统计留档")]
    [Description("把语言/情绪/强度使用次数与最近投递写入 Storage/TeasePlay/stats.json。")]
    public bool EnableStats { get; set; } = true;

    [DisplayName("称呼")]
    [Description("交付提示词里如何称呼对方，留空则用「主人」。")]
    public string MasterLabel { get; set; } = "对方";
}
