namespace Cardinal.Mods;

/// <summary>What Patch did for mod items: the number each one got on this PC, and the files it wrote (none without mod items).</summary>
public sealed record HangerPatchResult(IReadOnlyDictionary<string, int> Numbers, IReadOnlyList<string> Files);

/// <summary>
/// Mods that add items by name carry them as a manifest, since only the player's own PC knows every mod installed
/// beside them. Patch reads all of them, picks every item's number (Hangers), and builds one more mod from them on
/// top of everything installed, above every other mod, so a table two mods change keeps both. Same mods, same
/// numbers, same bytes, on every PC. That's what co-op checks. (๑•̀ㅂ•́)و
/// </summary>
public static class HangerPatch
{
    public const string Name = "CardinalHangers";

    // Above the merged patch's 9999, which also replaces the item tables: equal priorities are left to chance.
    public const int Priority = ModProject.MergedPriority + 1;

    const string ManifestFolder = ModBuilder.DataFolder + "Hangers/";

    /// <summary>Where a mod's build keeps its manifest, under Cardinal's own folder in the .pak.</summary>
    public static string ManifestPath(ModProject project) => ManifestFolder + project.BaseName() + ".json";

    /// <summary>
    /// Rebuilds the mod items' patch from the mods installed now, after removing the old one and the registry patch,
    /// which has to be rebuilt after it (RegistryPatch.Build). With no mod items installed, it leaves none behind.
    /// Needs the mappings only when there are mod items.
    /// </summary>
    public static HangerPatchResult Build(Settings settings)
    {
        var mods = ModBuilder.ModsFolder(settings);
        var patch = new ModProject { Name = Name, Priority = Priority };
        // The registry patch still lists the last Patch's mod items, which would look like the game's own; Patch
        // rebuilds it right after this anyway.
        foreach (var file in ModBuilder.Extensions.Select(ext => Path.Combine(mods, patch.FileName() + ext)).Append(Path.Combine(mods, RegistryPatch.FileName + ".pak")))
            try
            {
                File.Delete(file);
            }
            catch (IOException)
            {
                throw new IOException($"{Path.GetFileName(file)} is in use. Close the game and try again.");
            }

        List<ModProject> manifests;
        using (var provider = Game.Mount(settings, true, mappings: false))
            manifests = provider.Files.Keys
                .Where(k => k.StartsWith(ManifestFolder, StringComparison.OrdinalIgnoreCase) && k.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                .Order(StringComparer.OrdinalIgnoreCase)
                .Select(k => ModProject.FromBytes(provider.SaveAsset(k)) ?? throw new EditException($"{Path.GetFileNameWithoutExtension(k)}'s list of mod items can't be read."))
                .ToList();
        if (manifests.Count == 0)
            return new HangerPatchResult(new Dictionary<string, int>(), []);
        if (settings.Problems().FirstOrDefault() is { } setup)
            throw new EditException($"Mods that add items need Cardinal set up to place them. {setup}");

        using var game = Game.Open(settings, true);
        var numbers = Hangers.Numbers(game, manifests.SelectMany(m => m.Hangers).ToList());
        var numbered = manifests.Select(m => Hangers.Resolve(m, numbers)).ToList();
        var merged = numbered.Count == 1 ? numbered[0] : ModMerge.Merge(numbered).Merged;
        merged.Name = Name;
        merged.Priority = Priority;
        merged.Hangers = [];
        if (merged.Changes == 0)
            return new HangerPatchResult(numbers, []);
        var files = ModBuilder.Build(game, settings, merged, mods, ModConflicts.Scan(settings));
        return new HangerPatchResult(numbers, files);
    }
}
