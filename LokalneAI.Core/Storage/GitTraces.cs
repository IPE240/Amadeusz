namespace LokalneAI.Core.Storage;

/// <summary>Wynik szukania śladów gita w folderze (<see cref="GitTraces.Scan"/>).</summary>
public sealed class GitTraceScan
{
    /// <summary>Pełne ścieżki znalezionych plików i folderów (<c>.git</c>, <c>.gitmodules</c>, <c>.gitattributes</c>, <c>.gitconfig</c>, <c>.githooks</c>).</summary>
    public List<string> Findings { get; } = [];

    /// <summary>Folder był większy niż limit — nie cały został sprawdzony.</summary>
    public bool Truncated { get; set; }
}

/// <summary>
/// „Policjant od gita” (decyzja właściciela z 2026-11-27): w folderze instalacji, w folderach umiejętności i w wiedzy użytkownika
/// nie może być plików ani folderów gita. Folder <c>.git</c> z hakami i konfiguracją, <c>.gitattributes</c> z filtrami czy
/// <c>.gitmodules</c> to instrukcje dla gita — program, który potem uruchomi w takim miejscu gita (albo agent AI pracujący w tym
/// folderze), wykonałby cudze polecenia. <c>.gitignore</c> to zwykła lista nazw i jest dozwolony. Umiejętność ze śladem nie jest wczytywana.
/// </summary>
public static class GitTraces
{
    /// <summary>Nazwy plików i folderów uznawane za ślad gita (bez względu na wielkość liter).</summary>
    public static readonly IReadOnlyList<string> Names = [".git", ".gitmodules", ".gitattributes", ".gitconfig", ".githooks"];

    /// <summary>Najwięcej wpisów (plików i folderów) oglądanych w jednym przeszukaniu.</summary>
    public const int DefaultMaxEntries = 100_000;

    /// <summary>Czy nazwa pliku albo folderu (sama nazwa, bez ścieżki) to ślad gita.</summary>
    public static bool IsTrace(string? name)
        => name is not null && Names.Contains(name.Trim(), StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Przeszukuje folder z podfolderami. Nie wchodzi do znalezionego folderu <c>.git</c>, do dowiązań ani do folderów z
    /// <paramref name="skip"/> (pełne ścieżki, np. kopie repozytoriów programu). Brak folderu = pusty wynik; folder, którego
    /// nie da się odczytać, jest pomijany.
    /// </summary>
    public static GitTraceScan Scan(string? root, IEnumerable<string>? skip = null, int maxEntries = DefaultMaxEntries)
    {
        var result = new GitTraceScan();
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
        {
            return result;
        }

        var skipped = (skip ?? []).Where(s => !string.IsNullOrWhiteSpace(s)).Select(Normalize).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var pending = new Stack<string>();
        pending.Push(Path.GetFullPath(root));
        var seen = 0;
        while (pending.Count > 0)
        {
            var folder = pending.Pop();
            IEnumerable<string> entries;
            try
            {
                entries = Directory.EnumerateFileSystemEntries(folder).ToList();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var entry in entries.OrderBy(e => e, StringComparer.OrdinalIgnoreCase))
            {
                if (++seen > maxEntries)
                {
                    result.Truncated = true;
                    return result;
                }

                if (IsTrace(Path.GetFileName(entry)))
                {
                    result.Findings.Add(entry);
                    continue;
                }

                try
                {
                    var attributes = File.GetAttributes(entry);
                    if ((attributes & FileAttributes.Directory) != 0 && (attributes & FileAttributes.ReparsePoint) == 0 && !skipped.Contains(Normalize(entry)))
                    {
                        pending.Push(entry);
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // Wpis zniknął albo nie da się go odczytać — następny.
                }
            }
        }

        return result;
    }

    /// <summary>
    /// Czy znalezisko dotyczy folderu: leży w nim (na dowolnej głębokości) albo w którymś z folderów nad nim — <c>.git</c> obok
    /// folderu <c>profile</c> obejmuje wszystkie umiejętności w środku.
    /// </summary>
    public static bool Affects(string finding, string folder)
    {
        var container = Normalize(Path.GetDirectoryName(Path.GetFullPath(finding)) ?? finding);
        var target = Normalize(folder);
        return IsInside(container, target) || IsInside(target, container);
    }

    private static bool IsInside(string parent, string child)
        => child.Equals(parent, StringComparison.OrdinalIgnoreCase)
            || child.StartsWith(parent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
}
