namespace Buoy.App.Services;

/// <summary>
/// 远端静态内容地址。应用直接从仓库 raw 文件读取 JSON；
/// 换 GitHub / GitLab 托管时只需改这里，并同步 update/*.json 里的插件下载直链。
/// </summary>
public static class RemoteResources
{
    public const string RawBase = "https://gitee.com/goguanli/buoy/raw/master/";

    public const string GitHubRawBase = "https://raw.githubusercontent.com/goguanli/buoy/master/";

    public const string ContentUrl = RawBase + "update/content.json";

    public const string PluginCatalogUrl = RawBase + "update/plugins.json";
}
