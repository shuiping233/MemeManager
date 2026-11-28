namespace MemeManager.Infrastructure;

/// <summary>
/// Core 层本地化文本桥接：默认原样返回 key，由 UI 壳层初始化时注入真实本地化委托。
/// </summary>
public static class CoreLocalization
{
    private static Func<string, string> _provider = static key => key;

    public static void SetProvider(Func<string, string> provider)
        => _provider = provider ?? (static key => key);

    public static string Get(string key) => _provider(key);
}
