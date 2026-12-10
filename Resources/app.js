(function () {
  "use strict";

  const LANGS = [
    ["auto", "自动"], ["mix", "混合"], ["ja", "日本語"], ["zh", "中文"],
    ["tw", "繁中"], ["en", "English"], ["ko", "한국어"], ["es", "Español"],
    ["fr", "Français"], ["de", "Deutsch"], ["ru", "Русский"], ["th", "ไทย"],
    ["vi", "Tiếng Việt"], ["id", "Bahasa Indonesia"]
  ];
  const MOODS = [
    ["auto", "自动"], ["zako", "杂鱼"], ["clumsy", "手笨"], ["slow", "磨蹭"],
    ["lose", "输了"], ["idle", "还没到"], ["clingy", "黏人"],
    ["praise", "嘴硬夸奖"], ["gentle", "温柔收住"]
  ];
  const PACKS = [["banter", "通用吐槽"], ["zako", "雌小鬼"], ["gentle", "温柔"], ["all", "全部"]];
  const PERSONAS = [["neutral", "通用"], ["catgirl", "猫娘"]];

  const $ = (id) => document.getElementById(id);
  const state = {
    pack: "banter", persona: "neutral", personaLabel: "", masterLabel: "",
    lang: "auto", mood: "auto", level: 2, strength: 100,
    count: 1, multi: false, auto: false, interval: 0,
    delivery: "join", quiet: "23:00-08:00"
  };
  let previewLine = null;
  let promptText = "";
  let libraryLimit = 50;
  let toastTimer = 0;

  function esc(s) {
    return String(s == null ? "" : s).replace(/[&<>"']/g, c =>
      ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" })[c]);
  }
  async function api(path) {
    const r = await fetch(path, { cache: "no-store" });
    return await r.json();
  }
  async function set(key, value, quiet) {
    try {
      const d = await api("/api/set?key=" + encodeURIComponent(key) + "&value=" + encodeURIComponent(value));
      if (!d.ok && !quiet) toast("设置失败：" + key, true);
      return d.ok;
    } catch (e) { if (!quiet) toast("连接失败", true); return false; }
  }
  function toast(msg, err) {
    const t = $("toast");
    t.textContent = msg;
    t.className = "toast show" + (err ? " err" : "");
    clearTimeout(toastTimer);
    toastTimer = setTimeout(() => { t.className = "toast"; }, 2200);
  }
  function segmented(container, items, current, onPick) {
    container.innerHTML = "";
    items.forEach(([value, label]) => {
      const b = document.createElement("button");
      b.textContent = label;
      b.dataset.value = value;
      if (value === current) b.className = "active";
      b.onclick = () => {
        onPick(value);
        Array.from(container.children).forEach(x => x.classList.toggle("active", x.dataset.value === value));
      };
      container.appendChild(b);
    });
  }
  function chips(container, items, current, onPick) {
    container.innerHTML = "";
    items.forEach(([value, label]) => {
      const b = document.createElement("button");
      b.className = "chip" + (value === current ? " on" : "");
      b.textContent = label;
      b.onclick = () => {
        onPick(value);
        Array.from(container.children).forEach(x => x.classList.toggle("on", x === b));
      };
      container.appendChild(b);
    });
  }
  function pickParams() {
    return "lang=" + encodeURIComponent(state.lang) +
      "&mood=" + encodeURIComponent(state.mood) +
      "&level=" + state.level;
  }
  let previewTimer = 0;
  function schedulePreview() {
    clearTimeout(previewTimer);
    previewTimer = setTimeout(doPreview, 220);
  }

  function renderPreview(line, meta) {
    previewLine = line;
    if (!line) {
      $("preview").innerHTML = '<p class="placeholder">没有匹配的台词，换个参数试试。</p>';
      $("quoteMeta").innerHTML = "";
      $("stageTitle").textContent = "暂无结果";
      return;
    }
    const p = line.payload || {};
    $("preview").innerHTML = '<p class="line">' + esc(line.text) + "</p>";
    $("quoteMeta").innerHTML =
      '<span class="tag primary">' + esc(p.language_name || line.lang) + "</span>" +
      '<span class="tag">' + esc(p.category_name || line.category) + "</span>" +
      '<span class="tag">强度 ' + line.intensity + "/5</span>" +
      '<span class="tag">' + esc(p.pack || line.pack || "") + "</span>" +
      (p.tone ? '<span class="tag">' + esc(p.tone) + "</span>" : "");
    $("stageTitle").textContent = meta || "预览 · " + (p.line_id || line.id);
    if (p.romaji) $("quoteMeta").innerHTML += '<span class="tag">读音 ' + esc(p.romaji) + "</span>";
    if (p.translation_zh) $("quoteMeta").innerHTML += '<span class="tag">' + esc(p.translation_zh) + "</span>";
  }

  function stat(n, label) {
    return '<div class="stat"><b>' + esc(n) + "</b><span>" + esc(label) + "</span></div>";
  }
  function renderStats(s) {
    const bank = s.bank || {};
    const sel = s.selector || {};
    const packs = bank.packs || {};
    const langs = bank.languages || {};
    const levels = bank.levels || {};
    $("stats").innerHTML =
      stat(bank.total || 0, "总句数") +
      stat(packs.banter || 0, "通用吐槽") +
      stat(packs.zako || 0, "雌小鬼") +
      stat(packs.gentle || 0, "温柔收住") +
      stat(sel.total || 0, "已使用") +
      stat(Object.keys(langs).length, "语种") +
      stat(s.autoCount || 0, "本轮自动");

    $("version").textContent = "台词库 v" + (bank.version || "?") + " · " + (bank.total || 0) + " 句";
    $("foot").textContent = "面板 " + s.panel + " · " + (s.paused ? "已收住" : "运行正常") +
      " · 人设 " + (s.config.personaMode || "neutral") + " · 词包 " + (s.config.vocabularyPack || "banter");
    $("status").className = "pill" + (s.paused ? " off" : "");
    $("status").innerHTML = "<i></i>" + (s.paused ? "已收住" : "运行正常");

    const host = $("host");
    host.textContent = "宿主主动搭话：" + (s.hostProactive ? "开启" : "关闭") +
      " · 生效间隔 " + s.hostInterval + " 分钟" +
      (s.quietNow ? " · 当前处于免打扰时段" : " · 当前不在免打扰时段");

    const grid = bank.grid || {};
    const heatMoods = ["zako", "clumsy", "slow", "lose", "idle", "clingy", "praise", "gentle"];
    const heatLangs = ["ja", "zh", "tw", "en", "ko", "es", "fr", "de", "ru", "th", "vi", "id"];
    let rows = "<tr><th>语言</th>" + heatMoods.map(m => "<th>" + esc(m) + "</th>").join("") + "</tr>";
    heatLangs.forEach(l => {
      let cells = "<td><b>" + esc(l) + "</b></td>";
      heatMoods.forEach(m => {
        let n = 0;
        for (let lv = 1; lv <= 5; lv++) n += (grid[l + "/" + m + "/" + lv] || 0);
        const alpha = n === 0 ? 0 : Math.min(1, 0.16 + n * 0.06);
        cells += '<td style="background:rgba(91,110,225,' + alpha.toFixed(2) + ')">' + n + "</td>";
      });
      rows += "<tr>" + cells + "</tr>";
    });
    $("heat").innerHTML = '<table>' + rows + "</table>";

    $("recentStrip").innerHTML = (sel.recent || []).length
      ? (sel.recent || []).map(x => '<span class="chip">' + esc(x) + "</span>").join("")
      : '<span class="empty">暂无</span>';
  }

  async function loadLibrary(append) {
    const params = "limit=" + libraryLimit +
      "&lang=" + encodeURIComponent($("libLang").value.trim()) +
      "&mood=" + encodeURIComponent($("libMood").value.trim()) +
      "&pack=" + encodeURIComponent($("libPack").value.trim());
    const d = await api("/api/library?" + params);
    $("library").innerHTML = (d.lines || []).map(l =>
      "<div><code>" + esc(l.id) + "</code> · " + esc(l.text) +
      (l.meaning ? " —— " + esc(l.meaning) : "") + "</div>").join("") || "<div>没有匹配台词</div>";
  }

  async function doPreview() {
    const d = await api("/api/preview?" + pickParams());
    if (d.ok) renderPreview(d.line, null); else toast(d.error || "预览失败", true);
  }
  async function doPick() {
    const d = await api("/api/pick?" + pickParams() + "&count=" + state.count);
    if (d.ok && d.lines && d.lines.length) {
      renderPreview(d.lines[0], "已取 " + d.lines.length + " 句（已消耗）");
      promptText = d.prompt || "";
      $("prompt").hidden = false;
      $("prompt").textContent = promptText;
      toast("已取 " + d.lines.length + " 句，提示词已生成");
    } else toast("取句失败", true);
    loadState();
  }

  async function loadState() {
    try {
      const s = await api("/api/state");
      if (!s.ok) { $("status").textContent = "状态读取失败"; return; }
      const c = s.config || {};
      state.pack = c.vocabularyPack || "banter";
      state.persona = c.personaMode || "neutral";
      state.personaLabel = c.personaLabel || "";
      state.masterLabel = c.masterLabel || "";
      state.lang = "auto"; state.mood = "auto";
      state.level = c.defaultIntensity || 2;
      state.strength = c.outputStrength == null ? 100 : c.outputStrength;
      state.count = c.tauntCount || 1;
      state.multi = !!c.multiLine;
      state.auto = !!c.autoTaunt;
      state.interval = c.autoIntervalMinutes || 0;
      state.delivery = c.proactiveDelivery || "join";
      state.quiet = c.quietHours || "23:00-08:00";

      segmented($("packs"), PACKS, state.pack, async v => { state.pack = v; await set("pack", v, true); schedulePreview(); });
      segmented($("personas"), PERSONAS, state.persona, async v => { state.persona = v; await set("persona", v, true); schedulePreview(); });
      $("personaLabel").value = state.personaLabel;
      $("masterLabel").value = state.masterLabel;
      chips($("langs"), LANGS, state.lang, v => { state.lang = v; schedulePreview(); });
      chips($("moods"), MOODS, state.mood, v => { state.mood = v; schedulePreview(); });

      $("level").value = state.level; $("levelText").textContent = state.level;
      $("strength").value = state.strength; $("strengthText").textContent = state.strength + "%";
      $("count").value = state.count; $("multi").checked = state.multi;
      $("auto").checked = state.auto; $("interval").value = state.interval;
      $("delivery").value = state.delivery; $("quiet").value = state.quiet;

      renderStats(s);
      loadLibrary(false);
    } catch (e) {
      $("status").className = "pill off";
      $("status").textContent = "连接失败：" + e.message;
    }
  }

  // tabs
  Array.from(document.querySelectorAll(".tab-btn")).forEach(btn => {
    btn.onclick = () => {
      Array.from(document.querySelectorAll(".tab-btn")).forEach(x => x.classList.toggle("active", x === btn));
      Array.from(document.querySelectorAll(".tab-page")).forEach(p =>
        p.classList.toggle("active", p.id === "page-" + btn.dataset.tab));
    };
  });

  $("level").oninput = () => {
    state.level = Number($("level").value);
    $("levelText").textContent = state.level;
    set("level", state.level, true);
    schedulePreview();
  };
  $("strength").oninput = () => {
    state.strength = Number($("strength").value);
    $("strengthText").textContent = state.strength + "%";
    set("strength", state.strength, true);
  };
  $("applyCount").onclick = async () => {
    state.count = Math.max(1, Math.min(1000, Number($("count").value) || 1));
    state.multi = $("multi").checked;
    $("count").value = state.count;
    await set("count", state.count); await set("multiline", state.multi ? "1" : "0");
    toast("每次句数已保存");
  };
  $("personaLabel").onchange = () => set("label", $("personaLabel").value.trim(), true);
  $("masterLabel").onchange = () => set("master", $("masterLabel").value.trim(), true);

  $("applyAuto").onclick = async () => {
    state.auto = $("auto").checked;
    state.interval = Math.max(0, Math.min(180, Number($("interval").value) || 0));
    state.delivery = $("delivery").value;
    state.quiet = $("quiet").value || "";
    $("interval").value = state.interval;
    await set("auto", state.auto ? "1" : "0");
    await set("interval", state.interval);
    await set("delivery", state.delivery);
    await set("quiet", state.quiet);
    toast("调度设置已保存");
    loadState();
  };
  $("tickBtn").onclick = async () => {
    const d = await api("/api/tick");
    toast(d.ok ? "已走一次自动链路" : (d.error || "触发失败"), !d.ok);
    if (d.ok) { promptText = d.prompt || ""; $("prompt").hidden = false; $("prompt").textContent = promptText; }
    loadState();
  };
  $("previewBtn").onclick = doPreview;
  $("refresh").onclick = doPreview;
  $("pickBtn").onclick = doPick;
  $("copyBtn").onclick = async () => {
    if (!promptText) {
      const d = await api("/api/pick?" + pickParams() + "&count=" + state.count);
      if (d.ok) promptText = d.prompt || "";
    }
    if (!promptText) { toast("没有可复制的提示词", true); return; }
    try {
      await navigator.clipboard.writeText(promptText);
      toast("提示词已复制");
    } catch (e) {
      $("prompt").hidden = false; $("prompt").textContent = promptText;
      toast("已展开提示词，请手动复制");
    }
  };
  $("stopBtn").onclick = async () => { await api("/api/stop"); toast("已收住"); loadState(); };
  $("openPanel").onclick = async () => { await api("/api/open"); };
  $("reload").onclick = async () => {
    const d = await api("/api/reloadbank");
    toast(d.ok ? "台词库已重载：" + d.total + " 句" : "重载失败", !d.ok);
    loadState();
  };
  $("libSearch").onclick = () => { libraryLimit = 50; loadLibrary(false); };
  $("libMore").onclick = () => { libraryLimit = Math.min(500, libraryLimit + 50); loadLibrary(false); };

  loadState();
})();
