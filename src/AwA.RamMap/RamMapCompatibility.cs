namespace AwA.RamMap;

internal static class RamMapCompatibility
{
    public const string Application = "RamMap";
    public const string Version = "1.0";
    public const string Architecture = "amd64";
    public const string Description = "RAMMap XML 1.0 · amd64";

    public static void Validate(string? application, string? version, string? architecture)
    {
        if (application is null) throw new InvalidDataException("RMP 根元素缺失。");
        if (!string.Equals(application, Application, StringComparison.Ordinal))
            throw new InvalidDataException($"不支持的 RMP 应用：{application}。支持范围：{Description}。");
        if (!string.Equals(version, Version, StringComparison.Ordinal))
            throw new InvalidDataException($"不支持的 RAMMap RMP 版本：{version ?? "未提供"}。支持范围：{Description}。");
        if (!string.Equals(architecture, Architecture, StringComparison.Ordinal))
            throw new InvalidDataException($"不支持的 RAMMap RMP 架构：{architecture ?? "未提供"}。支持范围：{Description}。");
    }
}
