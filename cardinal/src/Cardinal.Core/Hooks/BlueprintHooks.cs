using Cardinal.Mods;
using CUE4Parse.UE4.Assets;
using CUE4Parse.UE4.Objects.UObject;

namespace Cardinal.Hooks;

/// <summary>
/// The functions, delegates and dispatchers the game's Blueprints declare, read from the cooked files. Types are
/// written the way UE4SS's header dump writes them, so a Blueprint can be matched against a native delegate.
/// </summary>
static class BlueprintHooks
{
    const string DelegateSuffix = "__DelegateSignature";

    public static IEnumerable<Hook> Read(Game game, IReadOnlyDictionary<string, string> nativeClasses)
    {
        var registry = AssetRegistry.Read(game.Provider.SaveAsset(AssetRegistry.File));
        // Blueprint, WidgetBlueprint, AnimBlueprint, GameplayAbilityBlueprint and friends. The registry also lists DLC
        // nobody has installed, so a package that isn't there is simply skipped.
        foreach (var package in registry.OfClass(c => c.EndsWith("Blueprint")).Where(p => p.StartsWith("/Game/")))
        {
            var file = game.Spelling(AssetCopier.File(package));
            if (!game.Provider.Files.ContainsKey(file) || game.Package(file) is not IoPackage loaded)
                continue;
            // Only the functions get loaded. Everything else (widget trees, the class with its baked anim graphs) costs
            // minutes over the whole game and says nothing a function doesn't: 3 min 20 s down to a few seconds.
            for (var i = 0; i < loaded.ExportMap.Length; i++)
            {
                if (loaded.ResolveObjectIndex(loaded.ExportMap[i].ClassIndex)?.Name.Text != "Function"
                    || loaded.ExportsLazy[i].Value is not UFunction function
                    || function.FunctionFlags.HasFlag(EFunctionFlags.FUNC_UbergraphFunction))
                    continue;
                var hook = Function(package, function, nativeClasses);
                yield return hook;
                // An event dispatcher OnFoo always gets its signature as OnFoo__DelegateSignature beside it, so the
                // dispatcher can be named without opening the class. Cooking leaves FUNC_MulticastDelegate off them.
                if (hook.Kind == HookKind.Delegate && hook.Name.EndsWith(DelegateSuffix))
                    yield return hook with { Kind = HookKind.Dispatcher, Name = hook.Name[..^DelegateSuffix.Length], Signature = hook.Name, Types = [] };
            }
        }
    }

    static Hook Function(string package, UFunction function, IReadOnlyDictionary<string, string> nativeClasses)
    {
        var flags = function.FunctionFlags;
        var kind = flags.HasFlag(EFunctionFlags.FUNC_Delegate) ? HookKind.Delegate
            : flags.HasFlag(EFunctionFlags.FUNC_Exec) ? HookKind.Command
            : flags.HasFlag(EFunctionFlags.FUNC_NetServer) ? HookKind.Server
            : flags.HasFlag(EFunctionFlags.FUNC_NetClient) ? HookKind.Client
            : flags.HasFlag(EFunctionFlags.FUNC_NetMulticast) ? HookKind.Multicast
            : flags.HasFlag(EFunctionFlags.FUNC_Event) ? HookKind.Event
            : flags.HasFlag(EFunctionFlags.FUNC_BlueprintPure) ? HookKind.Getter
            : HookKind.Function;

        // A Blueprint function lists its locals beside its parameters (CallFunc_..., K2Node_..., Temp_...); only
        // the ones flagged Parm are real.
        var parameters = (function.ChildProperties ?? []).OfType<FProperty>().Where(p => p.PropertyFlags.HasFlag(EPropertyFlags.Parm)).ToList();
        var returned = parameters.FirstOrDefault(p => p.PropertyFlags.HasFlag(EPropertyFlags.ReturnParm));
        var passed = parameters.Where(p => p != returned).ToList();
        var types = passed.Select(p => Type(p, nativeClasses)).ToList();
        var list = passed.Select((p, i) => p.PropertyFlags.HasFlag(EPropertyFlags.OutParm) ? $"{types[i]}& {p.Name}" : $"{types[i]} {p.Name}");
        var signature = $"{(returned is null ? "void" : Type(returned, nativeClasses))} {function.Name}({string.Join(", ", list)})";
        return new Hook(kind, package, function.Outer?.Name.Text ?? function.Name, function.Name, signature, types.Select(HookIndex.Plain).ToList());
    }

    static string Type(FProperty property, IReadOnlyDictionary<string, string> nativeClasses)
    {
        string Class(FPackageIndex index) =>
            index.ResolvedObject is not { } resolved ? "UObject"
            : !resolved.GetPathName().StartsWith("/Script/") ? resolved.Name.Text
            : nativeClasses.GetValueOrDefault(resolved.Name.Text) ?? "U" + resolved.Name.Text;
        string Named(FPackageIndex index, string prefix) =>
            index.ResolvedObject is not { } resolved ? "uint8"
            : resolved.GetPathName().StartsWith("/Script/") && !resolved.Name.Text.StartsWith(prefix) ? prefix + resolved.Name.Text
            : resolved.Name.Text;

        // Subclasses before their parents: a soft class property is a class property is an object property.
        return property switch
        {
            FBoolProperty => "bool",
            FByteProperty b => b.Enum.IsNull ? "uint8" : Named(b.Enum, "E"),
            FEnumProperty e => Named(e.Enum, "E"),
            FInt8Property => "int8",
            FInt16Property => "int16",
            FIntProperty => "int32",
            FInt64Property => "int64",
            FUInt16Property => "uint16",
            FUInt32Property => "uint32",
            FFloatProperty => "float",
            FDoubleProperty => "double",
            FNameProperty => "FName",
            FStrProperty => "FString",
            FTextProperty => "FText",
            FSoftClassProperty c => $"TSoftClassPtr<{Class(c.MetaClass)}>",
            FClassProperty c => $"TSubclassOf<{Class(c.MetaClass)}>",
            FSoftObjectProperty o => $"TSoftObjectPtr<{Class(o.PropertyClass)}>",
            FWeakObjectProperty o => $"TWeakObjectPtr<{Class(o.PropertyClass)}>",
            FObjectProperty o => Class(o.PropertyClass) + "*",
            FInterfaceProperty i => $"TScriptInterface<{Named(i.InterfaceClass, "I")}>",
            FStructProperty s => Named(s.Struct, "F"),
            FArrayProperty a => $"TArray<{Type(a.Inner!, nativeClasses)}>",
            FSetProperty s => $"TSet<{Type(s.ElementProp!, nativeClasses)}>",
            FMapProperty m => $"TMap<{Type(m.KeyProp!, nativeClasses)}, {Type(m.ValueProp!, nativeClasses)}>",
            FDelegateProperty d => d.SignatureFunction.Name,
            FMulticastInlineDelegateProperty d => d.SignatureFunction.Name,
            FMulticastDelegateProperty d => d.SignatureFunction.Name,
            _ => property.GetType().Name[1..].Replace("Property", ""),
        };
    }
}
