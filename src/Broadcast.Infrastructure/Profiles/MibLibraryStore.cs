using System.Text.RegularExpressions;
using Broadcast.Protocols.Snmp;

namespace Broadcast.Infrastructure.Profiles;

public sealed record MibLibraryOptions(string MibsDirectory);

public sealed record MibLibraryEntry(
    string FileName,
    string ModuleName,
    long SizeBytes,
    DateTimeOffset UpdatedAt);

public sealed class MibLibraryStore(MibLibraryOptions options)
{
    private static readonly Regex SafeFileNameRegex = new("^[a-zA-Z0-9._-]{1,128}$", RegexOptions.Compiled);

    public Task<IReadOnlyList<MibLibraryEntry>> ListAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!Directory.Exists(options.MibsDirectory))
        {
            return Task.FromResult<IReadOnlyList<MibLibraryEntry>>([]);
        }

        var entries = new List<MibLibraryEntry>();
        foreach (var filePath in Directory.EnumerateFiles(options.MibsDirectory, "*", SearchOption.TopDirectoryOnly)
                     .OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            var info = new FileInfo(filePath);
            var text = File.ReadAllText(filePath);
            var parsed = MibParser.Parse(text);
            entries.Add(new MibLibraryEntry(
                FileName: info.Name,
                ModuleName: parsed.Modules.FirstOrDefault() ?? Path.GetFileNameWithoutExtension(info.Name),
                SizeBytes: info.Length,
                UpdatedAt: info.LastWriteTimeUtc));
        }

        return Task.FromResult<IReadOnlyList<MibLibraryEntry>>(entries);
    }

    public async Task<IReadOnlyList<(string FileName, string Content)>> LoadAllContentsAsync(
        CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(options.MibsDirectory))
        {
            return [];
        }

        var list = new List<(string FileName, string Content)>();
        foreach (var filePath in Directory.EnumerateFiles(options.MibsDirectory, "*", SearchOption.TopDirectoryOnly)
                     .OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            var content = await File.ReadAllTextAsync(filePath, cancellationToken).ConfigureAwait(false);
            list.Add((Path.GetFileName(filePath), content));
        }

        return list;
    }

    /// <summary>
    /// Loads only the base MIB files from /mibs that are transitively referenced via IMPORTS
    /// by the provided MIB contents, avoiding parsing unrelated MIBs in the library.
    /// </summary>
    public async Task<IReadOnlyList<(string FileName, string Content)>> LoadRequiredContentsAsync(
        IEnumerable<string> rootMibContents,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(rootMibContents);
        if (!Directory.Exists(options.MibsDirectory))
        {
            return [];
        }

        var moduleToFile = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var filePath in Directory.EnumerateFiles(options.MibsDirectory, "*", SearchOption.TopDirectoryOnly)
                     .OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            var text = await File.ReadAllTextAsync(filePath, cancellationToken).ConfigureAwait(false);
            var modName = MibParser.ExtractModuleName(text);
            moduleToFile.TryAdd(modName, filePath);
        }

        var loadedModules = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<string>();

        foreach (var root in rootMibContents)
        {
            loadedModules.Add(MibParser.ExtractModuleName(root));
            foreach (var imp in MibParser.ExtractImportedModules(root))
            {
                queue.Enqueue(imp);
            }
        }

        var required = new List<(string FileName, string Content)>();
        while (queue.Count > 0)
        {
            var neededModule = queue.Dequeue();
            if (!loadedModules.Add(neededModule))
            {
                continue;
            }

            if (!moduleToFile.TryGetValue(neededModule, out var filePath))
            {
                continue;
            }

            var content = await File.ReadAllTextAsync(filePath, cancellationToken).ConfigureAwait(false);
            required.Add((Path.GetFileName(filePath), content));

            foreach (var transitive in MibParser.ExtractImportedModules(content))
            {
                if (!loadedModules.Contains(transitive))
                {
                    queue.Enqueue(transitive);
                }
            }
        }

        return required;
    }

    public async Task<MibLibraryEntry> SaveAsync(
        string fileName,
        string content,
        CancellationToken cancellationToken = default)
    {
        var safeName = Path.GetFileName(fileName?.Trim() ?? string.Empty);
        if (string.IsNullOrWhiteSpace(safeName) || !SafeFileNameRegex.IsMatch(safeName))
        {
            throw new InvalidDataException("Invalid MIB file name.");
        }

        Directory.CreateDirectory(options.MibsDirectory);
        var root = GetNormalizedRoot();
        var target = Path.GetFullPath(Path.Combine(root, safeName));
        if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Invalid MIB file path.");
        }

        var temp = $"{target}.{Guid.NewGuid():N}.tmp";
        await File.WriteAllTextAsync(temp, content ?? string.Empty, cancellationToken).ConfigureAwait(false);
        File.Move(temp, target, overwrite: true);

        var info = new FileInfo(target);
        var parsed = MibParser.Parse(content ?? string.Empty);
        return new MibLibraryEntry(
            FileName: info.Name,
            ModuleName: parsed.Modules.FirstOrDefault() ?? Path.GetFileNameWithoutExtension(info.Name),
            SizeBytes: info.Length,
            UpdatedAt: info.LastWriteTimeUtc);
    }

    public Task<bool> DeleteAsync(string fileName, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var safeName = Path.GetFileName(fileName?.Trim() ?? string.Empty);
        if (string.IsNullOrWhiteSpace(safeName) || !SafeFileNameRegex.IsMatch(safeName) || !Directory.Exists(options.MibsDirectory))
        {
            return Task.FromResult(false);
        }

        var root = GetNormalizedRoot();
        var target = Path.GetFullPath(Path.Combine(root, safeName));
        if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase) || !File.Exists(target))
        {
            return Task.FromResult(false);
        }

        File.Delete(target);
        return Task.FromResult(true);
    }

    private string GetNormalizedRoot()
    {
        var full = Path.GetFullPath(options.MibsDirectory);
        return full.EndsWith(Path.DirectorySeparatorChar) ? full : full + Path.DirectorySeparatorChar;
    }
}
