using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Cardinal.Mods;

/// <summary>
/// Runs retoc (Truman Kilen and Archengius, MIT), which ships beside Cardinal, to convert between the game's
/// IoStore containers and the loose asset files UAssetAPI edits.
/// retoc downloads Oodle (oo2core_9_win64.dll) next to itself the first time it needs it, from the same OodleUE
/// builds as Cardinal's own download, and rejects any copy that doesn't match its pinned hash, so the player's own
/// Oodle file can't be handed to it.
/// </summary>
public static class Retoc
{
    const string EngineVersion = "UE5_3";

    /// <summary>
    /// Extracts one asset from the unmodded game into folder, at its path inside the game.
    /// retoc only reads the containers directly in the Paks folder, never ~mods, and a patch container wins over the base one.
    /// </summary>
    public static string Extract(Settings settings, string file, string folder) => Extract(settings, file, folder, settings.PaksFolder!);

    /// <summary>Extracts one asset from an installed mod's container, a .utoc under the Paks folder, into folder.</summary>
    public static string ExtractFrom(Settings settings, string container, string file, string folder) =>
        Extract(settings, file, folder, Beside(settings, container));

    static string Extract(Settings settings, string file, string folder, string input)
    {
        var (ok, output) = Tools.Run("retoc.exe", "-a", settings.HexKey(), "to-legacy", "--version", EngineVersion, "--no-shaders",
            "--filter", file, input, folder);
        var extracted = Path.Combine(folder, file);
        if (!ok || !File.Exists(extracted))
            throw new GameReadException($"{file} couldn't be extracted from the game files. {output}".Trim());
        return extracted;
    }

    // A mod's container can't be read alone: its assets lean on the game's global container for the engine's own
    // classes. So it gets a folder of its own beside that one, made of hard links, so nothing gets copied. A link keeps
    // the file it was made from, so a container rebuilt since gets a fresh folder.
    static string Beside(Settings settings, string container)
    {
        var utoc = Path.GetFullPath(container);
        var file = new FileInfo(utoc);
        return staged.GetOrAdd($"{utoc}|{file.Length}|{file.LastWriteTimeUtc.Ticks}", _ => Stage(settings, utoc));
    }

    static string Stage(Settings settings, string utoc)
    {
        var folder = Path.Combine(Path.GetTempPath(), "Cardinal", "beside-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var global = Path.Combine(settings.PaksFolder!, "global");
        var own = Path.ChangeExtension(utoc, null);
        foreach (var (from, ext) in new[] { (global, ".utoc"), (global, ".ucas"), (own, ".utoc"), (own, ".ucas"), (own, ".pak") })
            if (File.Exists(from + ext))
            {
                var to = Path.Combine(folder, Path.GetFileName(from) + ext);
                if (!CreateHardLink(to, from + ext, 0))
                    File.Copy(from + ext, to);
            }
        return folder;
    }

    static readonly ConcurrentDictionary<string, string> staged = new(StringComparer.OrdinalIgnoreCase);

    [DllImport("kernel32.dll", EntryPoint = "CreateHardLinkW", CharSet = CharSet.Unicode)]
    static extern bool CreateHardLink(string link, string existing, nint security);

    /// <summary>
    /// Packs every asset under folder into a container: name.utoc, .ucas and .pak in output.
    /// Anything that isn't an asset, like a .locres, is left out; Repak packs those into the .pak.
    /// </summary>
    public static IReadOnlyList<string> Pack(string folder, string output, string name)
    {
        Directory.CreateDirectory(output);
        var utoc = Path.Combine(output, name + ".utoc");
        var (ok, text) = Tools.Run("retoc.exe", "to-zen", "--version", EngineVersion, folder, utoc);
        string[] files = [utoc, Path.ChangeExtension(utoc, ".ucas"), Path.ChangeExtension(utoc, ".pak")];
        if (!ok || !files.All(File.Exists))
            throw new IOException($"Packing the mod failed. {text}".Trim());
        return files;
    }
}

/// <summary>
/// Runs repak (Truman Kilen, MIT or Apache-2.0), which ships beside Cardinal, to pack loose files into a plain .pak.
/// The game reads its text from .pak files rather than IoStore containers, so text mods go in one too.
/// </summary>
public static class Repak
{
    /// <summary>
    /// Writes everything under folder into output/name.pak, replacing the empty .pak retoc writes beside a container.
    /// Uncompressed and unencrypted, in the same pak version the game's own .pak files use.
    /// </summary>
    public static string Pack(string folder, string output, string name)
    {
        Directory.CreateDirectory(output);
        var pak = Path.Combine(output, name + ".pak");
        var (ok, text) = Tools.Run("repak.exe", "pack", "--version", "V11", "--mount-point", "../../../", "--quiet", folder, pak);
        if (!ok || !File.Exists(pak))
            throw new IOException($"Packing the text failed. {text}".Trim());
        return pak;
    }
}

static class Tools
{
    public static string Path(string exe) => System.IO.Path.Combine(AppContext.BaseDirectory, exe);

    public static (bool Ok, string Output) Run(string exe, params string[] arguments)
    {
        if (!File.Exists(Path(exe)))
            throw new SetupException($"{exe} is missing. It should be next to Cardinal.exe in {AppContext.BaseDirectory}");
        // repak and retoc pack on every core and write whatever finishes first, so the same mod built twice comes out
        // shuffled. Co-op mods compare paks byte for byte, so one thread it is: same mods, same bytes, every PC. (｀・ω・´)
        return RunFile(Path(exe), arguments, ("RAYON_NUM_THREADS", "1"));
    }

    /// <summary>Runs a program given by its full path, such as the Unreal editor, and returns its output.</summary>
    public static (bool Ok, string Output) RunFile(string file, string[] arguments, params (string Name, string Value)[] environment)
    {
        var start = new ProcessStartInfo(file)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = AppContext.BaseDirectory,
        };
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);
        foreach (var (name, value) in environment)
            start.Environment[name] = value;
        using var process = Process.Start(start)!;
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode == 0, (output + error.Result).Trim());
    }
}

/// <summary>A game file couldn't be read or converted.</summary>
public class GameReadException(string message) : Exception(message);
