using System.Text.Json;
using Mutagen.Bethesda;
using Mutagen.Bethesda.Environments;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Plugins.Binary.Parameters;
using Mutagen.Bethesda.Skyrim;

namespace SlotTool;

// =============================================================================
// import: 変更 JSON を読み、source 単位で「override-only ESL パッチ」を生成する。
//   - 各 source ごとに 1 つの .esp（<source>_SlotPatch.esp）。単一統合はしない（§2.6）。
//   - 変更レコードだけを GetOrAddAsOverride で取り込み、スロットを書き換える。
//   - 末尾ロードで該当レコードを override するため勝者を計算せず常に勝てる。
//   - override-only なので compact 不要で IsSmallMaster=true（ESL 化）が確実に通る（§2.9 実証済み）。
//   ※ stderr メッセージは GUI が捕捉して表示するため英語固定（文字化け回避）。
// =============================================================================
public static class ImportCommand
{
    // ★#3: Direct Overwrite（overwrite-original）でオリジナルへ書き戻す際、バニラ本体 ESM と
    //   Creation Club コンテンツへの上書きを禁止する。overwrite-original は「FormKey の定義元」へ
    //   書き戻すため、バニラ定義レコードのスロットを編集すると Skyrim.esm 等を破壊しうる（.bak はあるが致命的）。
    private static readonly HashSet<ModKey> ProtectedMods = new()
    {
        ModKey.FromNameAndExtension("Skyrim.esm"),
        ModKey.FromNameAndExtension("Update.esm"),
        ModKey.FromNameAndExtension("Dawnguard.esm"),
        ModKey.FromNameAndExtension("HearthFires.esm"),
        ModKey.FromNameAndExtension("Dragonborn.esm"),
    };

    private static bool IsCreationClub(ModKey mk)
        => mk.FileName.String.StartsWith("cc", StringComparison.OrdinalIgnoreCase);

    private static bool IsProtected(ModKey mk) => ProtectedMods.Contains(mk) || IsCreationClub(mk);

    public static int Run(string[] args)
    {
        string? inPath = GetOpt(args, "--in");
        if (string.IsNullOrWhiteSpace(inPath) || !File.Exists(inPath))
        {
            Console.Error.WriteLine("import: --in <file.json> (an existing file) is required");
            return 64;
        }

        ImportDoc? doc;
        try { doc = JsonSerializer.Deserialize<ImportDoc>(File.ReadAllText(inPath)); }
        catch (Exception ex) { Console.Error.WriteLine($"import: JSON parse failed: {ex.Message}"); return 65; }

        if (doc is null) { Console.Error.WriteLine("import: JSON is empty"); return 65; }
        if (doc.schema != "nifslot.import/1")
        {
            Console.Error.WriteLine($"import: unknown schema '{doc.schema}' (expected 'nifslot.import/1')");
            return 65;
        }
        if (doc.changes.Count == 0) { Console.Error.WriteLine("import: changes is empty"); return 0; }

        // ★Direct Overwrite（overwrite-original）: env が対象プラグインをメモリマップで保持したまま
        //   同じパスへ書き戻すと、書けても env 解放時に競合して非ゼロ終了になりうる（実機の「書けたがエラー」）。
        //   必要情報（DataFolder / load order）だけ取り出して env を先に閉じ、その後で書き込む。
        if (string.Equals(doc.output.mode, "overwrite-original", StringComparison.OrdinalIgnoreCase))
        {
            string df; List<ModKey> lo;
            using (var oenv = GameEnvironment.Typical.Skyrim(SkyrimRelease.SkyrimSE))
            {
                Console.Error.WriteLine($"DataFolder : {oenv.DataFolderPath}");
                Console.Error.WriteLine($"LoadOrder  : {oenv.LoadOrder.Count} listings");
                df = oenv.DataFolderPath.Path;
                lo = oenv.LoadOrder.ListedOrder.Select(l => l.ModKey).ToList();
            } // ← ここで対象プラグインのハンドル/マップを解放してから書く
            return RunOverwriteOriginal(df, lo, doc);
        }

        using var env = GameEnvironment.Typical.Skyrim(SkyrimRelease.SkyrimSE);
        Console.Error.WriteLine($"DataFolder : {env.DataFolderPath}");
        Console.Error.WriteLine($"LoadOrder  : {env.LoadOrder.Count} listings");

        string outDir = ResolveOutputDir(env.DataFolderPath.Path, doc.output);
        Directory.CreateDirectory(outDir);
        Console.Error.WriteLine($"OutputDir  : {outDir}");

        // source（省略時は FormKey 定義元）単位でパッチをまとめる
        var patches = new Dictionary<string, SkyrimMod>(StringComparer.OrdinalIgnoreCase);
        int applied = 0, unresolved = 0;

        foreach (var ch in doc.changes)
        {
            string groupBase = ResolveGroupBase(ch);
            if (groupBase.Length == 0)
            {
                Console.Error.WriteLine("  [warn] group resolution failed (source and FormKey both empty)");
                continue;
            }

            if (!patches.TryGetValue(groupBase, out var patch))
            {
                var modKey = ModKey.FromNameAndExtension(groupBase + "_SlotPatch.esp");
                string existingPath = Path.Combine(outDir, modKey.FileName.String);
                if (File.Exists(existingPath))
                {
                    // ★既存パッチをロードしてマージ（分割 export での上書き＝過去分消失を防ぐ）。
                    //   同一 FormKey は GetOrAddAsOverride が既存 override を返して更新、無ければ追加。
                    try
                    {
                        patch = SkyrimMod.CreateFromBinary(existingPath, SkyrimRelease.SkyrimSE);
                        Console.Error.WriteLine($"  [merge] loaded existing patch: {modKey.FileName.String} "
                            + $"(ARMA {patch.ArmorAddons.Count} / ARMO {patch.Armors.Count})");
                    }
                    catch (Exception ex)
                    {
                        Console.Error.WriteLine($"  [warn] failed to load existing patch (creating new, will overwrite): "
                            + $"{modKey.FileName.String}: {ex.Message}");
                        patch = new SkyrimMod(modKey, SkyrimRelease.SkyrimSE);
                    }
                }
                else
                {
                    patch = new SkyrimMod(modKey, SkyrimRelease.SkyrimSE);
                }
                patches[groupBase] = patch;
            }

            // ARMA（armaFormKey 指定時のみ）
            if (!string.IsNullOrWhiteSpace(ch.armaFormKey) && TryFormKey(ch.armaFormKey, out var armaKey))
            {
                if (env.LinkCache.TryResolve<IArmorAddonGetter>(armaKey, out var arma))
                {
                    var ov = patch.ArmorAddons.GetOrAddAsOverride(arma);
                    ov.BodyTemplate ??= new BodyTemplate();
                    ov.BodyTemplate.FirstPersonFlags = SlotFlags.FromSlotList(ch.armaSlots);
                    applied++;
                }
                else { unresolved++; Console.Error.WriteLine($"  [warn] ARMA unresolved: {ch.armaFormKey}"); }
            }

            // ARMO（armoFormKey 指定時のみ）
            if (!string.IsNullOrWhiteSpace(ch.armoFormKey) && TryFormKey(ch.armoFormKey, out var armoKey))
            {
                if (env.LinkCache.TryResolve<IArmorGetter>(armoKey, out var armo))
                {
                    var ov = patch.Armors.GetOrAddAsOverride(armo);
                    ov.BodyTemplate ??= new BodyTemplate();
                    ov.BodyTemplate.FirstPersonFlags = SlotFlags.FromSlotList(ch.armoSlots);
                    applied++;
                }
                else { unresolved++; Console.Error.WriteLine($"  [warn] ARMO unresolved: {ch.armoFormKey}"); }
            }
        }

        // ★master 並びを実ロードオーダー順に揃える（xEdit 警告回避・正規プラグインと同等の整列）
        var ordering = new MastersListOrderingByLoadOrder(
            env.LoadOrder.ListedOrder.Select(l => l.ModKey).ToList());

        int written = 0, skippedEmpty = 0;
        foreach (var patch in patches.Values)
        {
            // ★レコード 0 のパッチは書き出さない（FormKey 未解決などで header だけの空 esp が生成されるのを防ぐ）。
            if (patch.ArmorAddons.Count == 0 && patch.Armors.Count == 0)
            {
                skippedEmpty++;
                Console.Error.WriteLine($"  [skip] not writing (records=0): {patch.ModKey.FileName.String}");
                continue;
            }
            // override-only なので compact 不要で ESL 化可能（§2.9 実証）
            patch.IsSmallMaster = true;
            string outPath = Path.Combine(outDir, patch.ModKey.FileName.String);
            try
            {
                patch.WriteToBinary(outPath, new BinaryWriteParameters { MastersListOrdering = ordering });
                written++;
                Console.Error.WriteLine($"  -> {patch.ModKey.FileName.String} (ESL, {patch.ArmorAddons.Count} ARMA / {patch.Armors.Count} ARMO)");
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"  [error] write failed {patch.ModKey.FileName.String}: {ex.Message}");
            }
        }

        Console.Error.WriteLine($"Done. patches={written}, skipped-empty={skippedEmpty}, applied={applied}, unresolved={unresolved}");
        Console.Error.WriteLine($"Generated .esp in '{outDir}'. Enable it in MO2 (new plugins load last = override winner).");
        return 0;
    }

    // ★Direct Overwrite（output.mode == "overwrite-original"）:
    //   変更を定義元 mod（FormKey.ModKey）単位にまとめ、各プラグインを CreateFromBinary でロード →
    //   該当レコードのスロットを書き換え → 同パスへ書き戻す。書き戻し前に .bak を作る（既存 .bak は保持）。
    //   ESL/ESM 等の header フラグは CreateFromBinary が保持するため維持される。破壊的。
    private static int RunOverwriteOriginal(string dataFolder, List<ModKey> loadOrderKeys, ImportDoc doc)
    {
        // 各レコード編集を「定義元 mod（FormKey.ModKey）」へ振り分ける。
        //   1 つの change が ARMA と ARMO で別 mod を指すことがあるため、レコード単位で集計する。
        var armaEdits = new Dictionary<ModKey, List<(FormKey key, List<int> slots)>>();
        var armoEdits = new Dictionary<ModKey, List<(FormKey key, List<int> slots)>>();
        static void AddEdit(Dictionary<ModKey, List<(FormKey, List<int>)>> map, FormKey key, List<int> slots)
        {
            if (!map.TryGetValue(key.ModKey, out var l)) { l = new(); map[key.ModKey] = l; }
            l.Add((key, slots));
        }
        foreach (var ch in doc.changes)
        {
            if (!string.IsNullOrWhiteSpace(ch.armaFormKey) && TryFormKey(ch.armaFormKey, out var ak)) AddEdit(armaEdits, ak, ch.armaSlots);
            if (!string.IsNullOrWhiteSpace(ch.armoFormKey) && TryFormKey(ch.armoFormKey, out var ok)) AddEdit(armoEdits, ok, ch.armoSlots);
        }

        var allMods = new HashSet<ModKey>(armaEdits.Keys);
        allMods.UnionWith(armoEdits.Keys);

        var ordering = new MastersListOrderingByLoadOrder(loadOrderKeys);
        int applied = 0, unresolved = 0, written = 0, failed = 0, skippedProtected = 0;

        foreach (var modKey in allMods)
        {
            // ★#3: バニラ本体 ESM / Creation Club への直接上書きは拒否（破壊防止）。
            //   該当レコードはパッチ ESP 経路（Direct Overwrite を切る）で編集すること。
            if (IsProtected(modKey))
            {
                Console.Error.WriteLine($"  [skip] refusing to overwrite a protected plugin (vanilla/CC): {modKey.FileName}. "
                    + "Turn Direct Overwrite OFF to patch these via an override ESP instead.");
                skippedProtected++; continue;
            }

            string path = Path.Combine(dataFolder, modKey.FileName.String);
            if (!File.Exists(path))
            {
                Console.Error.WriteLine($"  [warn] source mod not found: {modKey.FileName} ({path})");
                failed++; continue;
            }
            // ★.bak（既存は保持＝最初の pristine を守る）
            try { string bak = path + ".bak"; if (!File.Exists(bak)) File.Copy(path, bak); }
            catch (Exception ex) { Console.Error.WriteLine($"  [warn] backup failed {modKey.FileName}: {ex.Message}"); }

            SkyrimMod mod;
            try { mod = SkyrimMod.CreateFromBinary(path, SkyrimRelease.SkyrimSE); }
            catch (Exception ex) { Console.Error.WriteLine($"  [error] load failed {modKey.FileName}: {ex.Message}"); failed++; continue; }

            if (armaEdits.TryGetValue(modKey, out var aList))
                foreach (var (key, slots) in aList)
                {
                    var rec = mod.ArmorAddons.FirstOrDefault(a => a.FormKey == key);
                    if (rec is not null) { rec.BodyTemplate ??= new BodyTemplate(); rec.BodyTemplate.FirstPersonFlags = SlotFlags.FromSlotList(slots); applied++; }
                    else { unresolved++; Console.Error.WriteLine($"  [warn] ARMA not defined here: {key}"); }
                }
            if (armoEdits.TryGetValue(modKey, out var oList))
                foreach (var (key, slots) in oList)
                {
                    var rec = mod.Armors.FirstOrDefault(a => a.FormKey == key);
                    if (rec is not null) { rec.BodyTemplate ??= new BodyTemplate(); rec.BodyTemplate.FirstPersonFlags = SlotFlags.FromSlotList(slots); applied++; }
                    else { unresolved++; Console.Error.WriteLine($"  [warn] ARMO not defined here: {key}"); }
                }

            try
            {
                // ★元プラグインをそのまま書き戻す（BodyTemplate フラグのみ変更）。ESL フラグ付きで
                //   FormID が 0x800 未満の「規約外だが実ゲームでは動く」mod を壊さないよう、
                //   下位レンジ違反チェック（"Lower FormKey range was violated"）と FormID compaction を無効化する。
                mod.WriteToBinary(path, new BinaryWriteParameters
                {
                    MastersListOrdering = ordering,
                    LowerRangeDisallowedHandler = ALowerRangeDisallowedHandlerOption.NoCheck,
                    FormIDCompaction = FormIDCompactionOption.NoCheck,
                });
                written++;
                Console.Error.WriteLine($"  -> overwritten (overwrite-original): {modKey.FileName.String}");
            }
            catch (Exception ex) { Console.Error.WriteLine($"  [error] write failed {modKey.FileName}: {ex.Message}"); failed++; }
        }

        Console.Error.WriteLine($"Done (overwrite-original). mods written={written}, failed={failed}, "
            + $"skipped-protected={skippedProtected}, applied={applied}, unresolved={unresolved}");
        Console.Error.WriteLine("Wrote directly into the original plugins (.bak kept). Ensure these mods are managed by MO2.");
        if (skippedProtected > 0)
            Console.Error.WriteLine($"NOTE: {skippedProtected} vanilla/CC plugin(s) were NOT overwritten. "
                + "Edit those records with Direct Overwrite OFF (an override patch ESP will be generated instead).");
        return (failed > 0 && written == 0) ? 1 : 0;
    }

    // source（"Nurse.esp"）→ "Nurse"。省略時は FormKey の定義元 mod 名から導く。
    private static string ResolveGroupBase(ImportChange ch)
    {
        string s = ch.source;
        if (string.IsNullOrWhiteSpace(s))
        {
            string fk = !string.IsNullOrWhiteSpace(ch.armoFormKey) ? ch.armoFormKey : ch.armaFormKey;
            if (TryFormKey(fk, out var key)) s = key.ModKey.FileName.String;
        }
        s = s.Trim();
        if (s.Length == 0) return "";
        int dot = s.LastIndexOf('.');
        return dot > 0 ? s[..dot] : s;
    }

    private static bool TryFormKey(string s, out FormKey key)
    {
        try { key = FormKey.Factory(s.Trim()); return true; }
        catch { key = default; return false; }
    }

    private static string ResolveOutputDir(string dataFolder, ImportOutput output)
    {
        if (string.Equals(output.mode, "absolute", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(output.path))
            return output.path;
        string rel = string.IsNullOrWhiteSpace(output.path) ? "SlotPatches" : output.path;
        return Path.Combine(dataFolder, rel);
    }

    private static string? GetOpt(string[] args, string name)
    {
        int i = Array.IndexOf(args, name);
        return (i >= 0 && i + 1 < args.Length) ? args[i + 1] : null;
    }
}
