using System.IO;
using Echokraut.DataClasses;

namespace Echokraut.Helper.Functional;

/// <summary>Where an audio package (<c>*.ekpack</c>) goes by default.</summary>
public static class PackagePaths
{
    public const string DefaultFileName = "echokraut-audio" + AudioPackageFormat.Extension;

    /// <summary>
    /// Next to the user's audio, so the file lands somewhere they already know. Without a save location the plain
    /// file name: export then fails with a readable message instead of writing to the game folder.
    /// </summary>
    public static string DefaultPackagePath(string? localSaveLocation) =>
        string.IsNullOrWhiteSpace(localSaveLocation)
            ? DefaultFileName
            : Path.Combine(localSaveLocation.Trim(), DefaultFileName);
}
