namespace SlotTool;

// =============================================================================
// JSON 交換スキーマ（MUTAGEN_MIGRATION.md §2.5 #2）
// FormKey は Mutagen 正規形 "000800:Nurse.esp"。スロットは int 配列(30..61)。
// =============================================================================

public sealed class ExportDoc
{
    public string schema { get; set; } = "nifslot.export/1";
    public string game { get; set; } = "SkyrimSE";
    public List<ExportRecord> records { get; set; } = new();
}

public sealed class ExportRecord
{
    public string source { get; set; } = "";        // 勝者 ARMO の所属 mod（per-source グルーピング用）
    public string armaFormKey { get; set; } = "";    // "000800:Nurse.esp"
    public string armaEditorId { get; set; } = "";   // 診断用（人間可読）
    public string armoFormKey { get; set; } = "";
    public string armoEditorId { get; set; } = "";
    public string malePath { get; set; } = "";       // ARMA WorldModel の生パス（meshes\ 前置なし）
    public string femalePath { get; set; } = "";
    public List<int> armoSlots { get; set; } = new();
    public List<int> armaSlots { get; set; } = new();
    // ★カラバリ: ARMA の AlternateTextures（シェイプ名→diffuse パス）を男女別に。
    public List<AltTexture> altMale { get; set; } = new();
    public List<AltTexture> altFemale { get; set; } = new();
}

public sealed class AltTexture
{
    public string shape { get; set; } = "";   // 上書き対象のシェイプ名（3D Name。索引文字列のことも）
    public int index { get; set; } = -1;       // ★3D Index（ジオメトリ順）。エンジンの実マッチはこちら
    public string diffuse { get; set; } = "";  // TXST の diffuse パス（meshes 不要・textures 相対）
}

// --- import 側 ---

public sealed class ImportDoc
{
    public string schema { get; set; } = "nifslot.import/1";
    public ImportOutput output { get; set; } = new();
    public List<ImportChange> changes { get; set; } = new();
}

public sealed class ImportOutput
{
    // "overwrite": DataFolder 配下の path（既定 "SlotPatches"）。MO2 経由なら overwrite に落ちる。
    // "absolute" : path をそのまま出力先にする（MO2/mods 配下の自作 mod など）。
    public string mode { get; set; } = "overwrite";
    public string path { get; set; } = "SlotPatches";
}

public sealed class ImportChange
{
    public string source { get; set; } = "";        // グルーピング用（省略時は FormKey の定義元 mod）
    public string armaFormKey { get; set; } = "";    // 空なら ARMA は対象外
    public List<int> armaSlots { get; set; } = new();
    public string armoFormKey { get; set; } = "";    // 空なら ARMO は対象外
    public List<int> armoSlots { get; set; } = new();
}
