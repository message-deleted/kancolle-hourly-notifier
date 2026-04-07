namespace KanColleHourlyNotifier;

/// <summary>
/// Discovers available ships by scanning subfolders under Resources/Audio/.
/// </summary>
public static class ShipManager
{
    private static readonly string AudioRoot = Path.Combine(
        AppContext.BaseDirectory, "Resources", "Audio");

    /// <summary>
    /// Returns all ship names (subfolder names) found in Resources/Audio/.
    /// Returns an empty array if the directory does not exist.
    /// </summary>
    public static string[] GetAvailableShips()
    {
        if (!Directory.Exists(AudioRoot))
            return [];

        return Directory
            .GetDirectories(AudioRoot)
            .Select(Path.GetFileName)
            .Where(name => !string.IsNullOrEmpty(name))
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToArray()!;
    }

    /// <summary>
    /// Returns all OGG files for the given ship and hour (0–23).
    /// Multiple files per hour are supported — the caller picks one randomly.
    ///
    /// Accepted filename formats (case-insensitive):
    ///   0.ogg, 00.ogg          — bare hour number
    ///   *-00.ogg, *_00.ogg     — anything followed by separator + zero-padded hour
    ///   *-0.ogg,  *_0.ogg      — same with unpadded hour
    /// </summary>
    public static string[] GetAudioPaths(string shipName, int hour)
    {
        if (string.IsNullOrEmpty(shipName))
            return [];

        var dir = Path.Combine(AudioRoot, shipName);
        if (!Directory.Exists(dir))
            return [];

        var suffixes = new[]
        {
            $"{hour}.ogg",
            $"{hour:D2}.ogg",
            $"-{hour:D2}.ogg",
            $"_{hour:D2}.ogg",
            $"-{hour}.ogg",
            $"_{hour}.ogg",
        };

        var allOgg = Directory.EnumerateFiles(dir, "*.ogg").ToArray();

        var matches = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var suffix in suffixes)
        {
            // Exact match (e.g. bare "0.ogg").
            var exact = Path.Combine(dir, suffix);
            if (File.Exists(exact))
                matches.Add(exact);

            // Suffix match (e.g. "Yamato_Kai-00.ogg", "Yamato_Kai-00_v2.ogg").
            foreach (var f in allOgg)
                if (f.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                    matches.Add(f);
        }

        return [.. matches];
    }

    /// <summary>
    /// Returns all introduction OGG files for the given ship.
    /// Matches introduction.ogg, introduction1.ogg, introduction2.ogg, etc.
    /// Returns an empty array if none exist.
    /// </summary>
    public static string[] GetIntroductionPaths(string shipName)
    {
        if (string.IsNullOrEmpty(shipName))
            return [];

        var dir = Path.Combine(AudioRoot, shipName);
        if (!Directory.Exists(dir))
            return [];

        return Directory
            .EnumerateFiles(dir, "*Introduction*.ogg")
            .ToArray();
    }

    /// <summary>
    /// Returns all OGG files in the ship folder whose name starts with "idle" (case-insensitive).
    /// Returns an empty array if none exist.
    /// </summary>
    public static string[] GetIdlePaths(string shipName)
    {
        if (string.IsNullOrEmpty(shipName))
            return [];

        var dir = Path.Combine(AudioRoot, shipName);
        if (!Directory.Exists(dir))
            return [];

        return [
            ..Directory.EnumerateFiles(dir, "*Secretary*.ogg"),
            ..Directory.EnumerateFiles(dir, "*Idle*.ogg"),
        ];
    }
}
