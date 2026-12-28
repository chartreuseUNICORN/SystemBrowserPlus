namespace SbPlus.Core.Symbols.Editing;

/// <summary>Writes several files beside their final place, then puts all of them there or none.</summary>
/// <param name="replace">Takes the place of <see cref="File.Replace(string, string, string)"/>, for tests.</param>
internal sealed class FileSet(string folder, Action<string, string, string>? replace = null)
{
    private readonly List<(string Temporary, string Target, string Backup)> _files = [];
    private bool _keepBackups;

    public void Add(string name, Action<string> write)
    {
        var unique = Path.Combine(folder, "~" + Guid.NewGuid().ToString("N"));
        // Keeps the extension of a picture for the one who writes it; other names must not look like a symbol.
        var extension = Path.GetExtension(name);
        var temporary = unique + (extension.Equals(".json", StringComparison.OrdinalIgnoreCase) ? ".tmp" : extension);
        _files.Add((temporary, Path.Combine(folder, name), unique + ".bak"));
        write(temporary);
    }

    public void Commit()
    {
        var done = 0;
        try
        {
            foreach (var (temporary, target, backup) in _files)
            {
                if (File.Exists(target)) Replace(temporary, target, backup);
                else File.Move(temporary, target);
                done++;
            }
        }
        catch
        {
            for (var i = done; i >= 0; i--) PutBack(_files[i], wasDone: i < done);
            throw;
        }
    }

    private void Replace(string temporary, string target, string backup)
    {
        try
        {
            if (replace is not null) replace(temporary, target, backup);
            else File.Replace(temporary, target, backup, ignoreMetadataErrors: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException && !IsReadOnly(target))
        {
            // Some network drives and cloud folders cannot replace a file in one go. It may already have been moved away.
            if (File.Exists(target)) File.Move(target, backup);
            File.Move(temporary, target);
        }
    }

    /// <summary>A file someone protected stays as it is.</summary>
    private static bool IsReadOnly(string file) => File.Exists(file) && (File.GetAttributes(file) & FileAttributes.ReadOnly) != 0;

    private void PutBack((string Temporary, string Target, string Backup) file, bool wasDone)
    {
        try
        {
            // Also for the one that failed: Windows can have moved the old file away by then.
            if (File.Exists(file.Backup))
            {
                if (File.Exists(file.Target)) File.Delete(file.Target);
                File.Move(file.Backup, file.Target);
            }
            else if (wasDone)
            {
                File.Delete(file.Target);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _keepBackups = true; // The others are still put back, and what went wrong first is what the user gets to see.
        }
    }

    public void CleanUp()
    {
        foreach (var (temporary, _, backup) in _files)
        {
            TryDelete(temporary);
            if (!_keepBackups) TryDelete(backup);
        }
    }

    private static void TryDelete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A leftover is harmless; the symbol itself is saved.
        }
    }
}
