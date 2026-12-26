using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using FlipDock.Core.Apps;

namespace FlipDock.App.Services;

/// <summary>
/// Builds the application catalog from Start Menu shortcuts (resolved through WScript.Shell) and
/// packaged apps from shell:AppsFolder (Shell.Application). Failures are per-item and never fatal.
/// </summary>
public sealed class AppCatalogService
{
    private static readonly HashSet<string> AllowedTargetExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".com", ".bat", ".cmd", ".msc", ".cpl", ".appref-ms",
    };

    private static readonly HashSet<string> SkippedFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Startup", "Автозавантаження",
    };

    private static readonly string[] NoiseFragments =
    [
        "uninstall", "деінстал", "видал", "readme", "help", "довідк", "license", "ліценз",
        "телеметр", "мовні параметри", "telemetry",
    ];

    private static readonly StringComparer NameComparer =
        StringComparer.Create(CultureInfo.GetCultureInfo("uk-UA"), ignoreCase: true);

    public Task<IReadOnlyList<CatalogApp>> LoadAsync()
    {
        // Shell COM objects are happiest on an STA thread; scanning stays off the UI thread.
        var completion = new TaskCompletionSource<IReadOnlyList<CatalogApp>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                completion.SetResult(Load());
            }
            catch (Exception ex)
            {
                completion.SetException(ex);
            }
        })
        {
            IsBackground = true,
            Name = "FlipDock catalog scan",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task;
    }

    public IReadOnlyList<CatalogApp> Load()
    {
        var byId = new Dictionary<string, CatalogApp>(StringComparer.OrdinalIgnoreCase);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        ScanStartMenu(byId, names);
        ScanAppsFolder(byId, names);

        return byId.Values
            .OrderBy(a => a.Name, NameComparer)
            .ThenBy(a => a.Target, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Creates a catalog entry for a file picked by the user (.exe, .lnk, .bat, ...).</summary>
    public CatalogApp? FromFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return null;
        }

        return FromShortcut(path) ?? FromExecutable(path);
    }

    private static void ScanStartMenu(Dictionary<string, CatalogApp> byId, HashSet<string> names)
    {
        string[] roots =
        [
            Environment.GetFolderPath(Environment.SpecialFolder.Programs),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
        ];

        foreach (var root in roots)
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            {
                continue;
            }

            foreach (var link in SafeEnumerateLinks(root))
            {
                var app = FromShortcut(link);
                if (app is null)
                {
                    continue;
                }

                if (byId.TryAdd(app.Id, app))
                {
                    names.Add(app.Name);
                }
            }
        }
    }

    private static IEnumerable<string> SafeEnumerateLinks(string root)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System,
            MatchCasing = MatchCasing.CaseInsensitive,
        };

        IEnumerable<string> files;
        try
        {
            files = Directory.EnumerateFiles(root, "*.lnk", options);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            yield break;
        }

        foreach (var file in files)
        {
            if (!SkippedFolders.Any(folder => file.Contains(Path.DirectorySeparatorChar + folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
            {
                yield return file;
            }
        }
    }

    private static CatalogApp? FromShortcut(string linkPath)
    {
        var name = Path.GetFileNameWithoutExtension(linkPath);
        if (IsNoiseName(name))
        {
            return null;
        }

        var info = ResolveShortcut(linkPath);
        if (info is null)
        {
            return null;
        }

        var target = info.Value.Target.Trim();
        if (target.Length == 0 || !AllowedTargetExtensions.Contains(Path.GetExtension(target)) || !File.Exists(target))
        {
            return null;
        }

        return new CatalogApp
        {
            Id = PinnedApp.ExeId(target),
            Name = name,
            Target = target,
            Arguments = info.Value.Arguments.Trim(),
            WorkingDirectory = info.Value.WorkingDirectory.Trim(),
            IconSource = target,
            Kind = "shortcut",
        };
    }

    private static CatalogApp? FromExecutable(string path)
    {
        var extension = Path.GetExtension(path);
        if (!AllowedTargetExtensions.Contains(extension))
        {
            return null;
        }

        return new CatalogApp
        {
            Id = PinnedApp.ExeId(path),
            Name = Path.GetFileNameWithoutExtension(path),
            Target = path,
            IconSource = path,
            Kind = "exe",
        };
    }

    private static (string Target, string Arguments, string WorkingDirectory)? ResolveShortcut(string linkPath)
    {
        object? shell = null;
        object? shortcut = null;
        try
        {
            var type = Type.GetTypeFromProgID("WScript.Shell");
            if (type is null)
            {
                return null;
            }

            shell = Activator.CreateInstance(type);
            if (shell is null)
            {
                return null;
            }

            dynamic wsh = shell;
            shortcut = wsh.CreateShortcut(linkPath);
            dynamic link = shortcut;
            var target = (string)(link.TargetPath ?? string.Empty);
            var arguments = (string)(link.Arguments ?? string.Empty);
            var workingDirectory = (string)(link.WorkingDirectory ?? string.Empty);
            return (target, arguments, workingDirectory);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
        finally
        {
            Release(shortcut);
            Release(shell);
        }
    }

    private static void ScanAppsFolder(Dictionary<string, CatalogApp> byId, HashSet<string> names)
    {
        object? shell = null;
        object? folder = null;
        object? items = null;
        try
        {
            var type = Type.GetTypeFromProgID("Shell.Application");
            if (type is null)
            {
                return;
            }

            shell = Activator.CreateInstance(type);
            if (shell is null)
            {
                return;
            }

            dynamic shellApp = shell;
            folder = shellApp.NameSpace("shell:AppsFolder");
            if (folder is null)
            {
                return;
            }

            dynamic ns = folder;
            items = ns.Items();
            dynamic list = items!;
            var count = (int)list.Count;

            for (var i = 0; i < count; i++)
            {
                object? item = null;
                try
                {
                    item = list.Item(i);
                    if (item is null)
                    {
                        continue;
                    }

                    dynamic entry = item;
                    var isFolder = (bool)entry.IsFolder;
                    if (isFolder)
                    {
                        continue;
                    }

                    var name = ((string?)entry.Name ?? string.Empty).Trim();
                    var parsingName = ((string?)entry.Path ?? string.Empty).Trim();
                    if (name.Length == 0 || parsingName.Length == 0)
                    {
                        continue;
                    }

                    // UWP entries have AUMIDs like "Package_PublisherId!App"; classic apps are covered by shortcuts.
                    if (!parsingName.Contains('!') || IsNoiseName(name) || names.Contains(name))
                    {
                        continue;
                    }

                    var app = new CatalogApp
                    {
                        Id = PinnedApp.AumidId(parsingName),
                        Name = name,
                        Target = PinnedApp.AppsFolderTargetPrefix + parsingName,
                        AppUserModelId = parsingName,
                        IconSource = PinnedApp.AumidPrefix + parsingName,
                        Kind = "packaged",
                    };

                    if (byId.TryAdd(app.Id, app))
                    {
                        names.Add(name);
                    }
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    // One broken shell item must not abort the catalog.
                }
                finally
                {
                    Release(item);
                }
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            AppLog.Error("Не вдалося перелічити shell:AppsFolder", ex);
        }
        finally
        {
            Release(items);
            Release(folder);
            Release(shell);
        }
    }

    private static bool IsNoiseName(string name) =>
        NoiseFragments.Any(fragment => name.Contains(fragment, StringComparison.OrdinalIgnoreCase));

    private static void Release(object? comObject)
    {
        if (comObject is not null && Marshal.IsComObject(comObject))
        {
            try
            {
                Marshal.FinalReleaseComObject(comObject);
            }
            catch (Exception)
            {
                // Ignore COM release failures on shutdown paths.
            }
        }
    }
}
