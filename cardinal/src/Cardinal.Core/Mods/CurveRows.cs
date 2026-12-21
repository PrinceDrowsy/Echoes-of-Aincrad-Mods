using UAssetAPI;
using UAssetAPI.ExportTypes;
using UAssetAPI.PropertyTypes.Objects;
using UAssetAPI.PropertyTypes.Structs;
using UAssetAPI.UnrealTypes;

namespace Cardinal.Mods;

/// <summary>
/// A curve table's rows. UAssetAPI has no curve tables, so their rows ride along as the export's leftover bytes: a count,
/// the mode, then each curve by name. They're read into fields when first needed and written back over those bytes.
/// </summary>
sealed class CurveRows
{
    readonly NormalExport export;
    readonly byte mode;

    public List<StructPropertyData> Rows { get; } = [];

    CurveRows(UAsset asset, NormalExport export)
    {
        this.export = export;
        var reader = new AssetBinaryReader(new MemoryStream(export.Extras), asset);
        var count = reader.ReadInt32();
        mode = reader.ReadByte();
        // ECurveTableMode: 1 is simple curves, 2 rich ones. 0 is an empty table, which has no rows to type anyway.
        var type = FName.DefineDummy(asset, mode == 2 ? "RichCurve" : "SimpleCurve");
        for (var i = 0; i < count; i++)
        {
            var row = new StructPropertyData(reader.ReadFName()) { StructType = type };
            row.Read(reader, false, 1);
            Rows.Add(row);
        }
    }

    public static CurveRows? Of(UAsset asset) =>
        asset.Exports.OfType<NormalExport>().FirstOrDefault(e => e.GetExportClassType()?.ToString() == "CurveTable") is { } export
            ? new CurveRows(asset, export)
            : null;

    public void Store()
    {
        var bytes = new MemoryStream();
        var writer = new AssetBinaryWriter(bytes, export.Asset);
        writer.Write(Rows.Count);
        writer.Write(mode);
        foreach (var row in Rows)
        {
            writer.Write(row.Name);
            row.Write(writer, false);
        }
        export.Extras = bytes.ToArray();
    }
}

/// <summary>
/// A simple curve's key, which Unreal saves natively as two floats and UAssetAPI doesn't know. Kept as two float
/// fields, Time and Value, so a path like Keys[2].Value reaches them like any other field. UAssetAPI finds this class by
/// itself, in any loaded assembly that references it.
/// </summary>
public sealed class SimpleCurveKeyPropertyData : PropertyData<List<PropertyData>>
{
    static readonly FString Type = new("SimpleCurveKey");

    public SimpleCurveKeyPropertyData(FName name) : base(name) { }

    public SimpleCurveKeyPropertyData() { }

    public override FString PropertyType => Type;

    public override bool HasCustomStructSerialization => true;

    public override void Read(AssetBinaryReader reader, bool includeHeader, long leng1, long leng2 = 0,
        PropertySerializationContext serializationContext = PropertySerializationContext.Normal)
    {
        if (includeHeader)
            ReadEndPropertyTag(reader);
        Value =
        [
            new FloatPropertyData(FName.DefineDummy(reader.Asset, "Time")) { Value = reader.ReadSingle() },
            new FloatPropertyData(FName.DefineDummy(reader.Asset, "Value")) { Value = reader.ReadSingle() },
        ];
    }

    public override int Write(AssetBinaryWriter writer, bool includeHeader,
        PropertySerializationContext serializationContext = PropertySerializationContext.Normal)
    {
        if (includeHeader)
            WriteEndPropertyTag(writer);
        foreach (var field in Value.Cast<FloatPropertyData>())
            writer.Write(field.Value);
        return sizeof(float) * 2;
    }

    // Clone copies the list but shares its floats, and then a copied key would edit the one it came from.
    protected override void HandleCloned(PropertyData res) =>
        ((SimpleCurveKeyPropertyData)res).Value = Value.Select(f => (PropertyData)f.Clone()).ToList();
}
