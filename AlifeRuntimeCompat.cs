using System;
using System.Diagnostics;
using System.Reflection;
using System.Threading.Tasks;

namespace presents.TeasePlay;

/// <summary>
/// 跨端兼容：新框架有 Alife.Foundation.AlifeRuntime，PC 5.2.1 没有。
/// 反射调用，老框架回退 Process.Start，避免引用不存在的类型导致整包编译失败。
/// </summary>
internal static class AlifeRuntimeCompat
{
    public static Task OpenUrlAsync(string urlOrPath)
    {
        try
        {
            foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type? t = asm.GetType("Alife.Foundation.AlifeRuntime");
                MethodInfo? m = t?.GetMethod("OpenUrlAsync", BindingFlags.Public | BindingFlags.Static);
                if (m != null)
                    return m.Invoke(null, new object?[] { urlOrPath }) as Task ?? Task.CompletedTask;
            }
        }
        catch { }

        try
        {
            Process.Start(new ProcessStartInfo(urlOrPath) { UseShellExecute = true });
        }
        catch { }
        return Task.CompletedTask;
    }
}
