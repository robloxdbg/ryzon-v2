using System.Diagnostics;

namespace Rbx.Api.Infrastructure;

internal static class StudioRcc
{
    // This is the release matched to the Ryzon player. Runtime support still needs an end-to-end proof.
    internal const string MatchedBuild = "0.712.0.7120919";

    internal static string? CheckPrerequisites(IConfiguration config)
    {
        if (config["Rcc:Studio:Build"] != MatchedBuild)
            return $"Set Rcc:Studio:Build to the matched build {MatchedBuild}.";
        if (config["Rcc:Studio:Executable"] is not { Length: > 0 } executable
            || !Path.IsPathFullyQualified(executable)
            || !File.Exists(executable))
            return "Set Rcc:Studio:Executable to the absolute path of an existing Studio executable.";

        try
        {
            var info = FileVersionInfo.GetVersionInfo(executable);
            var build = string.Join(".", (info.FileVersion ?? "").Split(',', StringSplitOptions.TrimEntries));
            if (!string.Equals(info.OriginalFilename, "RobloxStudioBeta.exe", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(info.InternalName, "RobloxStudioBeta.exe", StringComparison.OrdinalIgnoreCase))
                return "Rcc:Studio:Executable does not identify a Roblox Studio executable.";
            if (build != MatchedBuild)
                return $"Studio executable metadata does not match build {MatchedBuild}.";
        }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
        {
            return "Could not read the Studio executable version metadata.";
        }

        return null;
    }
}
