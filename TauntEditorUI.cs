using System;
using Alife.Framework;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

namespace presents.TeasePlay;

/// <summary>模块详情页：保留框架默认配置表单，再加面板入口与状态速览。</summary>
public sealed class TauntEditorUI : ModuleUIBase<TauntModule, TauntConfig>
{
    protected override void BuildRenderTree(RenderTreeBuilder b)
    {
        // 必须调基类，否则默认配置表单不渲染
        base.BuildRenderTree(b);

        int s = 0;
        b.OpenElement(s++, "div");
        b.AddAttribute(s++, "style", "padding:16px 18px;font-size:14px;line-height:1.8");

        b.OpenElement(s++, "div");
        b.AddAttribute(s++, "style", "opacity:.75;margin-bottom:12px");
        b.AddContent(s++, "人设通用的挑逗玩闹：12 语种 / 8 情绪 / 5 档，默认中性吐槽词包，雌小鬼为可选词包。默认不主动开口。");
        b.CloseElement();

        b.OpenElement(s++, "div");
        b.AddAttribute(s++, "style", "display:flex;gap:10px;align-items:center;flex-wrap:wrap;margin-bottom:12px");

        b.OpenElement(s++, "button");
        b.AddAttribute(s++, "style", "padding:7px 16px;border-radius:8px;border:1px solid #4a7fd0;background:#2b4a7a;color:#fff;cursor:pointer");
        b.AddAttribute(s++, "onclick", EventCallback.Factory.Create(this, OpenPanel));
        b.AddContent(s++, "打开台词面板");
        b.CloseElement();

        b.OpenElement(s++, "code");
        b.AddAttribute(s++, "style", "padding:5px 10px;background:rgba(127,127,127,.16);border-radius:6px;font-size:12px");
        b.AddContent(s++, Module?.PanelUrl ?? "(面板未启动)");
        b.CloseElement();
        b.CloseElement();

        b.OpenElement(s++, "div");
        b.AddAttribute(s++, "style", "background:rgba(127,127,127,.10);border:1px solid rgba(127,127,127,.28);border-radius:10px;padding:10px 14px");
        b.AddContent(s++, Module?.QuickStatus ?? "状态加载中…");
        b.CloseElement();

        b.OpenElement(s++, "div");
        b.AddAttribute(s++, "style", "margin-top:10px;opacity:.6;font-size:12px");
        b.AddContent(s++, "AI 工具：tauntnow / tauntspeak / tauntpreview / tauntlibrary / tauntstatus / tauntsetstyle / tauntsetlang / tauntsetmood / tauntsetlevel / tauntsetcount / tauntauto / tauntstop / tauntpanel / tauntcheck");
        b.CloseElement();

        b.CloseElement();
    }

    void OpenPanel() => Module?.OpenPanel();
}
