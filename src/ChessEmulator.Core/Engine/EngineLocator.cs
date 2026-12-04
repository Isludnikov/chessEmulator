namespace ChessEmulator.Engine;

/// <summary>Поиск исполняемого файла Stockfish в типичных местах.</summary>
public static class EngineLocator
{
    private static readonly bool IsWindows = OperatingSystem.IsWindows();

    /// <summary>Расширение исполняемого файла: «.exe» в Windows, пусто в Linux и macOS.</summary>
    public static string ExecutableSuffix => IsWindows ? ".exe" : string.Empty;

    /// <summary>
    /// Имена, под которыми Stockfish раздаётся и ставится: в Windows это сборки с сайта,
    /// в Linux и macOS — пакет из менеджера («stockfish») и те же сборки с сайта без расширения.
    /// </summary>
    private static readonly string[] Names = IsWindows
        ?
        [
            "stockfish.exe",
            "stockfish-windows-x86-64-avx2.exe",
            "stockfish-windows-x86-64-bmi2.exe",
            "stockfish-windows-x86-64-sse41-popcnt.exe",
            "stockfish-windows-x86-64.exe"
        ]
        : OperatingSystem.IsMacOS()
            ?
            [
                "stockfish",
                "stockfish-macos-m1-apple-silicon",
                "stockfish-macos-x86-64-avx2",
                "stockfish-macos-x86-64-bmi2",
                "stockfish-macos-x86-64"
            ]
            :
            [
                "stockfish",
                "stockfish-ubuntu-x86-64-avx2",
                "stockfish-ubuntu-x86-64-bmi2",
                "stockfish-ubuntu-x86-64-sse41-popcnt",
                "stockfish-ubuntu-x86-64"
            ];

    /// <summary>
    /// Файловая система Windows и macOS не различает регистр, в Linux «Stockfish» и
    /// «stockfish» — разные файлы.
    /// </summary>
    internal static readonly StringComparer PathComparer =
        OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;

    /// <summary>Возвращает все найденные варианты движка (без повторов).</summary>
    public static List<string> FindAll()
    {
        var found = new List<string>();
        var seen = new HashSet<string>(PathComparer);

        foreach (var dir in CandidateDirectories())
        {
            if (string.IsNullOrWhiteSpace(dir)) continue;
            DirectoryInfo info;
            try
            {
                info = new DirectoryInfo(dir);
                if (!info.Exists) continue;
            }
            catch
            {
                continue;
            }

            found.AddRange(Names.Select(name => Path.Combine(info.FullName, name)).Where(path => File.Exists(path) && seen.Add(path)));

            // Прочие сборки: stockfish*.exe в Windows, stockfish* в Linux и macOS.
            try
            {
                found.AddRange(from file in info.EnumerateFiles("stockfish*" + ExecutableSuffix)
                               where LooksLikeEngine(file) && seen.Add(file.FullName)
                               select file.FullName);
            }
            catch
            {
                // нет прав на каталог — пропускаем
            }
        }

        return found;
    }

    public static string? FindFirst() => FindAll().FirstOrDefault();

    /// <summary>
    /// Без расширения под маску «stockfish*» попадает что угодно: архив, каталог исходников,
    /// файл лицензии. Движком считаем только файл без расширения-документа с правом запуска.
    /// </summary>
    private static bool LooksLikeEngine(FileInfo file)
    {
        if (IsWindows) return true;

        var extension = file.Extension.ToLowerInvariant();
        if (extension is ".txt" or ".md" or ".tar" or ".gz" or ".zip" or ".7z" or ".nnue" or ".pgn" or ".log")
            return false;

        try
        {
            const UnixFileMode anyExecute =
                UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
            return (file.UnixFileMode & anyExecute) != 0;
        }
        catch
        {
            return false;
        }
    }

    private static IEnumerable<string> CandidateDirectories()
    {
        var appDir = AppContext.BaseDirectory;
        yield return appDir;
        yield return Path.Combine(appDir, "engine");
        yield return Path.Combine(appDir, "engines");
        yield return Path.Combine(appDir, "stockfish");

        // Каталоги рядом с исходниками (удобно при запуске из IDE)
        var dir = new DirectoryInfo(appDir);
        for (var i = 0; i < 5 && dir.Parent != null; i++)
        {
            dir = dir.Parent;
            yield return Path.Combine(dir.FullName, "engine");
            yield return Path.Combine(dir.FullName, "engines");
        }

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrEmpty(localAppData))
        {
            yield return Path.Combine(localAppData, "ChessEmulator", "engine");
            yield return Path.Combine(localAppData, "Programs", "stockfish");
        }

        var specialFolders = IsWindows
            ? new[]
            {
                Environment.SpecialFolder.ProgramFiles,
                Environment.SpecialFolder.ProgramFilesX86,
                Environment.SpecialFolder.UserProfile
            }
            : [Environment.SpecialFolder.UserProfile];
        foreach (var special in specialFolders)
        {
            var root = Environment.GetFolderPath(special);
            if (string.IsNullOrEmpty(root)) continue;
            yield return Path.Combine(root, "Stockfish");
            yield return Path.Combine(root, "stockfish");
        }

        if (!IsWindows)
        {
            // Куда движок кладут пакетные менеджеры: apt — в /usr/games, Homebrew — в свой bin.
            yield return "/usr/games";
            yield return "/usr/local/games";
            yield return "/usr/bin";
            yield return "/usr/local/bin";
            yield return "/opt/homebrew/bin";
            yield return "/opt/local/bin";
            yield return "/snap/bin";
        }

        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(userProfile))
        {
            yield return Path.Combine(userProfile, "Downloads");
            yield return Path.Combine(userProfile, "Downloads", "stockfish");
            if (!IsWindows)
            {
                yield return Path.Combine(userProfile, ".local", "bin");
                yield return Path.Combine(userProfile, "bin");
            }
        }

        foreach (var pathDir in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
                 .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            yield return pathDir.Trim('"');
        }
    }
}
