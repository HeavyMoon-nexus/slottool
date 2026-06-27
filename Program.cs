using SlotTool;

// slottool <subcommand> [options]
//   export --out <file.json> [--include-vanilla]
//   import --in  <file.json>            （① では未実装）
if (args.Length == 0) return Usage();

// ★未処理例外を握り、明確な終了コード＋stderr 診断にする（GUI が stderr を捕捉して原因表示できる）。
try
{
    switch (args[0])
    {
        case "export":
            return ExportCommand.Run(args[1..]);
        case "import":
            return ImportCommand.Run(args[1..]);
        default:
            return Usage();
    }
}
catch (Exception ex)
{
    Console.Error.WriteLine($"[fatal] unhandled exception: {ex}");
    return 70;
}

static int Usage()
{
    Console.Error.WriteLine("slottool - Mutagen CLI for NIF Slot Sniper (no Synthesis dependency)");
    Console.Error.WriteLine("Usage:");
    Console.Error.WriteLine("  slottool export --out <file.json> [--include-vanilla]");
    Console.Error.WriteLine("  slottool import --in  <file.json>");
    Console.Error.WriteLine();
    Console.Error.WriteLine("Note: launch via MO2 (USVFS) to resolve the correct load order.");
    return 64;
}
