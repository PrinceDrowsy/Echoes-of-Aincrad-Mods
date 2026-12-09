namespace Cardinal.Hooks;

/// <summary>
/// What a hook is, from its UFUNCTION flags. Events and network calls always go through ProcessEvent, so a UE4SS
/// hook on them always fires. Native commands and plain functions only fire when the console, Blueprints or
/// reflection call them: C++ calling them straight walks right past the hook. Blueprint functions always run
/// through the script machine, so whatever their kind, their hooks fire.
/// </summary>
public enum HookKind { Function, Getter, Event, Command, Server, Client, Multicast, Delegate, Dispatcher }

/// <summary>
/// One function, delegate or dispatcher, from UE4SS's header dump or a Blueprint in the game's files. Module is the
/// native module, such as ROD, or a Blueprint's package, such as /Game/ROD/.../GA_SwordSkill_ChainAngler. Types are
/// the parameter types without const or references, which is what handler matching compares. Class is null for a
/// native delegate declared outside a class.
/// </summary>
public sealed record Hook(HookKind Kind, string Module, string? Class, string Name, string Signature, IReadOnlyList<string> Types)
{
    public string KindName => Kind.ToString().ToLowerInvariant();

    public bool Blueprint => Module.StartsWith('/');

    /// <summary>
    /// The object path RegisterHook wants, like /Script/ROD.RODAT_WaitParry:OnOwnerParry. Unreal drops the U, A or
    /// I in front of a native class name, and an interface's functions live on its U twin, so I goes too. A native
    /// delegate is really a function named after it, minus the F, plus __DelegateSignature. Blueprints keep their
    /// names as they are: ABP_ExtendedWeapon_C really starts with that A.
    /// </summary>
    public string Path
    {
        get
        {
            if (Blueprint)
                return $"{Module}.{Class}:{Name}";
            var name = Kind == HookKind.Delegate ? (Name.StartsWith('F') ? Name[1..] : Name) + "__DelegateSignature" : Name;
            return Class is null ? $"/Script/{Module}.{name}" : $"/Script/{Module}.{Bare(Class)}:{name}";
        }
    }

    internal static string Bare(string name)
    {
        name = name.Replace("DEPRECATED_", "");
        return name.Length > 1 && name[0] is 'U' or 'A' or 'I' && char.IsUpper(name[1]) ? name[1..] : name;
    }
}

/// <summary>
/// Every hookable thing in the game: native code from the UHTHeaderDump folder UE4SS writes, and Blueprints from the
/// game's own files, which the dump can't see. Either one alone works too.
/// </summary>
public sealed class HookIndex
{
    public const string DumpFolder = "UHTHeaderDump";

    public IReadOnlyList<Hook> Hooks { get; }

    HookIndex(IReadOnlyList<Hook> hooks) => Hooks = hooks;

    /// <summary>The header dump Cardinal Mappings leaves next to UE4SS, or null when there isn't one.</summary>
    public static string? Find(string? paks)
    {
        if (paks is null)
            return null;
        var win64 = Path.GetFullPath(Path.Combine(paks, "..", "..", "Binaries", "Win64"));
        return new[] { Path.Combine(win64, "ue4ss", DumpFolder), Path.Combine(win64, DumpFolder) }
            .FirstOrDefault(Directory.Exists);
    }

    /// <summary>Reads the header dump in headers, the game's Blueprints, or both.</summary>
    public static HookIndex Load(string? headers, Game? game)
    {
        var hooks = new List<Hook>();
        var bases = new Dictionary<string, string[]>();
        if (headers is not null)
        {
            if (!Directory.Exists(headers))
                throw new SetupException($"There's no header dump at {headers}.");
            foreach (var module in Directory.EnumerateDirectories(headers))
            {
                var name = Path.GetFileName(module);
                foreach (var file in Directory.EnumerateFiles(module, "*.h", SearchOption.AllDirectories))
                    Read(name, File.ReadLines(file), hooks, bases);
            }

            // UE4SS repeats an interface's functions in every class that implements it, but the function object
            // only exists on the interface, so those copies would show a path nothing answers to.
            var interfaces = hooks.Where(h => h.Class is ['I', ..] && h.Kind is not (HookKind.Delegate or HookKind.Dispatcher))
                .GroupBy(h => h.Class!).ToDictionary(g => g.Key, g => g.Select(h => h.Name).ToHashSet());
            hooks.RemoveAll(h => h.Class is not null && h.Kind is not (HookKind.Delegate or HookKind.Dispatcher)
                                 && bases.TryGetValue(h.Class, out var list)
                                 && list.Any(b => interfaces.TryGetValue(b, out var names) && names.Contains(h.Name)));
        }
        if (game is not null)
            // The dump's class names carry their U or A, which Blueprint types need to match native signatures.
            hooks.AddRange(BlueprintHooks.Read(game, bases.Keys.DistinctBy(Hook.Bare).ToDictionary(Hook.Bare)));
        return new HookIndex(hooks.OrderBy(h => !IsGame(h.Module)).ThenBy(h => h.Path, StringComparer.OrdinalIgnoreCase).ToList());
    }

    // The game's own code (ROD, RODLoadingScreen, RODMassEntity and /Game/ROD) goes before the engine's, since that's what people hunt for.
    static bool IsGame(string module) => module.StartsWith("ROD", StringComparison.Ordinal) || module.StartsWith("/Game/ROD/", StringComparison.Ordinal);

    /// <summary>The hooks where every word appears in the name, class, module, signature or kind, ignoring case.</summary>
    public IEnumerable<Hook> Find(string query, HookKind? kind = null)
    {
        var words = Scripts.ScriptIndex.Words(query);
        return words.Length == 0 ? [] : Hooks.Where(h => (kind is null || h.Kind == kind)
                                && Scripts.ScriptIndex.Matches(words, h.Name, h.Class, h.Module, h.Signature, h.KindName));
    }

    /// <summary>
    /// Functions whose parameters line up with a delegate's, type for type: very likely what runs when it
    /// broadcasts, since a handler has to match the signature. Only a hint, as the headers don't say who binds
    /// what. A delegate with no parameters matches every void() in the game, so it gets nothing.
    /// </summary>
    public IReadOnlyList<Hook> Handlers(Hook hook)
    {
        var types = Signature(hook);
        if (types.Count == 0)
            return [];
        // The delegate's own Blueprint or module first: with a signature as plain as (double, double), that's where
        // the real handler usually is.
        return Hooks.Where(h => h.Kind is not (HookKind.Delegate or HookKind.Dispatcher) && h.Types.SequenceEqual(types))
            .OrderBy(h => h.Module != hook.Module).ToList();
    }

    /// <summary>
    /// Handlers of the delegate or dispatcher with that name or path. Names repeat across classes (plenty of things
    /// have an OnDeath), so a name that means different signatures is refused rather than guessed; a path never repeats.
    /// </summary>
    public IReadOnlyList<Hook> Handlers(string name)
    {
        var named = Hooks.Where(h => h.Kind is HookKind.Delegate or HookKind.Dispatcher
                                     && (h.Name.Equals(name, StringComparison.OrdinalIgnoreCase) || h.Path.Equals(name, StringComparison.OrdinalIgnoreCase))).ToList();
        if (named.Count == 0)
            throw new ArgumentException($"The header dump has no delegate or dispatcher named {name}.");
        var signatures = named.Select(Signature).DistinctBy(types => string.Join(",", types)).Count();
        if (signatures > 1)
            throw new ArgumentException($"{name} means {named.Count} delegates or dispatchers with different parameters. Give one's path instead, such as "
                                        + named[0].Path + ", from find hooks.");
        return Handlers(named[0]);
    }

    // A dispatcher only names its delegate type, so its parameters are that delegate's. Blueprints each declare their
    // own, and plenty share a name (OnClicked__DelegateSignature), so a Blueprint's is looked up in its own package.
    IReadOnlyList<string> Signature(Hook hook) => hook.Kind == HookKind.Dispatcher
        ? Hooks.FirstOrDefault(h => h.Kind == HookKind.Delegate && h.Name == hook.Signature && (!hook.Blueprint || h.Module == hook.Module))?.Types ?? []
        : hook.Types;

    // UE4SS writes one declaration per line, every time, so a line scanner does the job without a C++ parser.
    static void Read(string module, IEnumerable<string> lines, List<Hook> hooks, Dictionary<string, string[]> bases)
    {
        string? type = null, function = null, property = null;
        foreach (var line in lines)
        {
            var text = line.Trim();
            if ((line.StartsWith("class ") || line.StartsWith("struct ")) && text.EndsWith('{'))
            {
                type = TypeName(line);
                bases[type] = BaseNames(line);
            }
            else if (text.StartsWith("UFUNCTION("))
                function = text;
            else if (text.StartsWith("UPROPERTY("))
                property = text;
            else if (text.Contains("DECLARE_DYNAMIC_"))
                hooks.Add(ReadDelegate(module, type, text));
            else if (function is not null && text.Length > 0)
            {
                hooks.Add(ReadFunction(module, type, function, text));
                function = null;
            }
            else if (property is not null && text.Length > 0)
            {
                if (Specifiers(property).Contains("BlueprintAssignable"))
                {
                    var parts = text.TrimEnd(';').Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    hooks.Add(new Hook(HookKind.Dispatcher, module, type, parts[^1], parts[^2], []));
                }
                property = null;
            }
        }
    }

    static string TypeName(string line)
    {
        var words = line.Split([' ', '{', ':'], StringSplitOptions.RemoveEmptyEntries);
        return words[1].EndsWith("_API") ? words[2] : words[1];
    }

    static string[] BaseNames(string line)
    {
        var colon = line.IndexOf(" : ");
        return colon < 0 ? [] : line[(colon + 3)..].TrimEnd('{', ' ').Split(',')
            .Select(b => b.Trim().Replace("public ", "")).ToArray();
    }

    static Hook ReadFunction(string module, string? type, string specifiers, string line)
    {
        var flags = Specifiers(specifiers);
        var kind = flags.Contains("Exec") ? HookKind.Command
            : flags.Contains("Server") ? HookKind.Server
            : flags.Contains("Client") ? HookKind.Client
            : flags.Contains("NetMulticast") ? HookKind.Multicast
            : flags.Contains("BlueprintImplementableEvent") || flags.Contains("BlueprintNativeEvent") ? HookKind.Event
            : flags.Contains("BlueprintPure") ? HookKind.Getter
            : HookKind.Function;
        var open = line.IndexOf('(');
        var name = line[..open].Split(' ', StringSplitOptions.RemoveEmptyEntries)[^1];
        var parameters = line[(open + 1)..line.LastIndexOf(')')];
        return new Hook(kind, module, type, name, line.TrimEnd(';'), Split(parameters).Select(ParameterType).ToList());
    }

    // DECLARE_DYNAMIC_[MULTICAST_][SPARSE_]DELEGATE[_RetVal][_TwoParams](...), arguments in Unreal's order:
    // the return type first for RetVal, then the name, an owner and property name for sparse ones, then type, name pairs.
    static Hook ReadDelegate(string module, string? type, string line)
    {
        var start = line.IndexOf("DECLARE_DYNAMIC_");
        var open = line.IndexOf('(', start);
        var macro = line[start..open];
        var args = Split(line[(open + 1)..line.LastIndexOf(')')]);
        var skip = macro.Contains("_RetVal") ? 1 : 0;
        var name = args[skip];
        if (macro.Contains("_SPARSE_"))
        {
            // UE4SS glues the owner onto a sparse delegate's name: FTakeAnyDamageSignatureUObject*, or
            // FOnControlSelectedBPControlRig inside UControlRig. Peel it back off (っ˘ω˘ς)
            var owner = name.EndsWith("UObject*") ? "UObject*" : type is null ? "" : Hook.Bare(type);
            if (owner.Length > 0 && name.EndsWith(owner))
                name = name[..^owner.Length];
            skip++;
        }
        skip++;
        var pairs = args.Skip(skip).Chunk(2).Where(p => p.Length == 2).ToList();
        var signature = $"{name}({string.Join(", ", pairs.Select(p => $"{p[0]} {p[1]}"))})";
        return new Hook(HookKind.Delegate, module, type, name, signature, pairs.Select(p => Plain(p[0])).ToList());
    }

    static string ParameterType(string parameter)
    {
        var declaration = parameter.Split('=')[0].Trim();
        var split = declaration.LastIndexOfAny([' ', '*', '&']);
        return Plain(declaration[..(split + 1)]);
    }

    internal static string Plain(string type) =>
        type.Replace("const ", "").Replace("&", "").Replace(" ", "");

    static HashSet<string> Specifiers(string macro)
    {
        var inside = macro[(macro.IndexOf('(') + 1)..macro.LastIndexOf(')')];
        return Split(inside).ToHashSet();
    }

    // Commas inside <...> or (...) belong to a template or a meta block, not to the list.
    static List<string> Split(string list)
    {
        var parts = new List<string>();
        int depth = 0, from = 0;
        for (var i = 0; i < list.Length; i++)
        {
            switch (list[i])
            {
                case '<' or '(':
                    depth++;
                    break;
                case '>' or ')':
                    depth--;
                    break;
                case ',' when depth == 0:
                    parts.Add(list[from..i].Trim());
                    from = i + 1;
                    break;
            }
        }
        if (list[from..].Trim() is { Length: > 0 } last)
            parts.Add(last);
        return parts;
    }
}
