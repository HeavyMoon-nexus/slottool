using System.Text.Json;
using Mutagen.Bethesda;
using Mutagen.Bethesda.Environments;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Plugins.Cache;
using Mutagen.Bethesda.Skyrim;

namespace SlotTool;

// =============================================================================
// export: ロードオーダーから ARMO/ARMA のスロット情報を JSON 出力する。
//   - §2.6 修正: skip 判定は「定義元」ではなく「勝者 mod」基準。
//     vanilla を override してスロットを変えるパッチ系 mod を取りこぼさない。
//   - 診断は stderr、JSON は --out のファイルへ（stdout を汚さない）。
// =============================================================================
public static class ExportCommand
{
    private static readonly HashSet<ModKey> ProtectedMods = new()
    {
        ModKey.FromNameAndExtension("Skyrim.esm"),
        ModKey.FromNameAndExtension("Update.esm"),
        ModKey.FromNameAndExtension("Dawnguard.esm"),
        ModKey.FromNameAndExtension("HearthFires.esm"),
        ModKey.FromNameAndExtension("Dragonborn.esm"),
    };

    public static int Run(string[] args)
    {
        string? outPath = GetOpt(args, "--out");
        if (string.IsNullOrWhiteSpace(outPath))
        {
            Console.Error.WriteLine("export: --out <file.json> is required");
            return 64;
        }
        bool includeVanilla = args.Contains("--include-vanilla");

        using var env = GameEnvironment.Typical.Skyrim(SkyrimRelease.SkyrimSE);
        Console.Error.WriteLine($"DataFolder : {env.DataFolderPath}");
        Console.Error.WriteLine($"LoadOrder  : {env.LoadOrder.Count} listings");
        Console.Error.WriteLine($"include-vanilla: {includeVanilla}");

        var doc = new ExportDoc();
        int skipVanilla = 0, skipCC = 0, skipNoArma = 0, skipNoPath = 0, skipUnresolved = 0;

        // 勝者コンテキストを走査（.Record=勝者レコード, .ModKey=勝者の所属 mod）
        foreach (var armoCtx in env.LoadOrder.PriorityOrder
                     .WinningContextOverrides<ISkyrimMod, ISkyrimModGetter, IArmor, IArmorGetter>(env.LinkCache))
        {
            var armo = armoCtx.Record;

            // ★§2.6: 勝者 mod 基準で除外（定義元基準ではない）。vanilla(5大ESM) と CC(cc*.esl) をスキップ。
            if (!includeVanilla)
            {
                if (ProtectedMods.Contains(armoCtx.ModKey)) { skipVanilla++; continue; }
                if (IsCreationClub(armoCtx.ModKey)) { skipCC++; continue; }
            }
            if (armo.Armature is null || armo.Armature.Count == 0) { skipNoArma++; continue; }

            var armoSlots = SlotFlags.ToSlotList(armo.BodyTemplate?.FirstPersonFlags);
            string source = armoCtx.ModKey.FileName.String;

            foreach (var armaLink in armo.Armature)
            {
                if (!armaLink.TryResolve(env.LinkCache, out var arma)) { skipUnresolved++; continue; }

                string male = arma.WorldModel?.Male?.File?.GivenPath ?? "";
                string female = arma.WorldModel?.Female?.File?.GivenPath ?? "";
                if (string.IsNullOrWhiteSpace(male) && string.IsNullOrWhiteSpace(female)) { skipNoPath++; continue; }

                doc.records.Add(new ExportRecord
                {
                    source = source,
                    armaFormKey = arma.FormKey.ToString(),
                    armaEditorId = arma.EditorID ?? "",
                    armoFormKey = armo.FormKey.ToString(),
                    armoEditorId = armo.EditorID ?? "",
                    malePath = male,
                    femalePath = female,
                    armoSlots = armoSlots,
                    armaSlots = SlotFlags.ToSlotList(arma.BodyTemplate?.FirstPersonFlags),
                    altMale = CollectAltTextures(arma.WorldModel?.Male, env.LinkCache),
                    altFemale = CollectAltTextures(arma.WorldModel?.Female, env.LinkCache),
                });
            }
        }

        var json = JsonSerializer.Serialize(doc, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(outPath, json);

        Console.Error.WriteLine($"Exported {doc.records.Count} records -> {outPath}");
        Console.Error.WriteLine($"  skipped: vanilla-winner={skipVanilla}, cc-winner={skipCC}, " +
                                $"no-armature={skipNoArma}, no-path={skipNoPath}, unresolved-arma={skipUnresolved}");
        return 0;
    }

    // ★カラバリ: ARMA の WorldModel.AlternateTextures を {shape, diffuse} に展開する。
    //   NewTexture(TXST FormLink) を解決し diffuse パスを取り出す。
    private static List<AltTexture> CollectAltTextures(IModelGetter? model, ILinkCache cache)
    {
        var list = new List<AltTexture>();
        if (model?.AlternateTextures == null) return list;
        foreach (var alt in model.AlternateTextures)
        {
            if (alt.NewTexture.TryResolve(cache, out var txst))
            {
                string diff = txst.Diffuse?.GivenPath ?? "";
                if (!string.IsNullOrWhiteSpace(diff))
                    // ★3D Index も出力。エンジンは Index でジオメトリにマッチするため、
                    //   C++ 側はこれを主キーにする（Name は索引文字列のことがあり名前一致しない）。
                    list.Add(new AltTexture { shape = alt.Name ?? "", index = alt.Index, diffuse = diff });
            }
        }
        return list;
    }

    // Creation Club コンテンツ判定。CC プラグインは "cc" 接頭辞の命名規約に従う
    // （ccBGSSSE…, ccQDRSSE…, ccCBHSSE… 等）。
    private static bool IsCreationClub(ModKey mk)
        => mk.FileName.String.StartsWith("cc", StringComparison.OrdinalIgnoreCase);

    private static string? GetOpt(string[] args, string name)
    {
        int i = Array.IndexOf(args, name);
        return (i >= 0 && i + 1 < args.Length) ? args[i + 1] : null;
    }
}
