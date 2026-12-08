using GP32.Link.Core.Protocol;

// GP32 Link Studio — CLI diagnostic tool
// Usage: gp32test <command> [args]
// Commands: info, ls [path], ids, end

if (args.Length == 0)
{
    Console.WriteLine("""
        GP32 Link Studio — Test CLI
        Usage: gp32test <command> [args]
          info                    Mostra info SMC (capacità, spazio libero)
          ls [path]               Lista directory sulla GP32 (default: GP:\)
          ids                     Mostra PDUID, SMCID, USER, PASS
          put <localfile> [gpdir] Upload file sulla GP32
          get <gpfile> <localfile> Download file dalla GP32
          end                     Esce da PC-Link mode
        """);
    return 1;
}

var cmd = args[0].ToLowerInvariant();

using var usb = new UsbTransport { VerboseHexDump = args.Contains("--hex") };

Console.WriteLine($"Connessione a GP32 (VID_0x{Gp32UsbIdentity.VendorId:X4}&PID_0x{Gp32UsbIdentity.ProductId:X4})...");
try
{
    usb.Connect();
}
catch (Exception ex)
{
    Console.WriteLine($"❌ Connessione fallita: {ex.Message}");
    Console.WriteLine("\n── Diagnostic log ──");
    foreach (var line in usb.DiagLog)
        Console.WriteLine($"  {line}");
    return 1;
}

Console.WriteLine("✅ Connesso!");
var proto = new Gp32Protocol(usb);

try
{
    switch (cmd)
    {
        case "info":
        {
            var info = proto.GetInfo();
            Console.WriteLine($"SMC capacity : {info.Capacity / 1024.0 / 1024:F1} MiB ({info.Capacity} bytes)");
            Console.WriteLine($"Bytes used   : {info.BytesUsed / 1024.0:F1} KiB ({info.BytesUsed} bytes)");
            Console.WriteLine($"Bytes free   : {info.BytesFree / 1024.0:F1} KiB ({info.BytesFree} bytes)");
            break;
        }

        case "ls":
        {
            var path = args.Length > 1 ? args[1] : null;
            Console.WriteLine($"Listing {Gp32Protocol.MkGpPath(path, true)}");
            var entries = proto.DirList(path);
            Console.WriteLine($"{entries.Count} elementi:");
            foreach (var e in entries)
                Console.WriteLine($"  {(e.IsDirectory ? "📁" : "📄")} {e.Name}{(e.IsDirectory ? "" : $"  ({e.Size} bytes)")}");
            break;
        }

        case "ids":
        {
            var ids = proto.GetIds();
            Console.WriteLine($"PDUID: {ids.PduId}");
            Console.WriteLine($"SMCID: {ids.SmcId}");
            Console.WriteLine($"USER : {System.Text.Encoding.ASCII.GetString(System.Text.Encoding.ASCII.GetBytes(ids.User)).Replace("\0", "")}");
            Console.WriteLine($"PASS : {System.Text.Encoding.ASCII.GetString(System.Text.Encoding.ASCII.GetBytes(ids.Pass)).Replace("\0", "")}");
            break;
        }

        case "put":
        {
            if (args.Length < 2) { Console.WriteLine("Usage: put <localfile> [gpdir]"); return 1; }
            var gpDir = args.Length > 2 ? args[2] : @"GP:\";
            Console.WriteLine($"Upload {args[1]} → {gpDir}");
            await proto.PutFileAsync(args[1], gpDir, Path.GetFileName(args[1]),
                new Progress<long>(b => Console.Write($"\r  {b} bytes...")));
            Console.WriteLine("\n✅ Upload completato.");
            break;
        }

        case "get":
        {
            if (args.Length < 3) { Console.WriteLine("Usage: get <gpfile> <localfile>"); return 1; }
            await using var fs = File.Create(args[2]);
            await proto.GetFileAsync(args[1], fs,
                new Progress<long>(b => Console.Write($"\r  {b} bytes...")));
            Console.WriteLine("\n✅ Download completato.");
            break;
        }

        case "mkdir":
        {
            if (args.Length < 2) { Console.WriteLine("Usage: mkdir <path>"); return 1; }
            proto.MkDir(args[1]);
            Console.WriteLine($"✅ Cartella {args[1]} creata.");
            break;
        }

        case "rm":
        {
            if (args.Length < 2) { Console.WriteLine("Usage: rm <gpfile>"); return 1; }
            proto.RmFile(args[1]);
            Console.WriteLine($"✅ File {args[1]} eliminato.");
            break;
        }

        case "rmdir":
        {
            if (args.Length < 2) { Console.WriteLine("Usage: rmdir <gpdir>"); return 1; }
            proto.RmDir(args[1]);
            Console.WriteLine($"✅ Cartella {args[1]} eliminata.");
            break;
        }

        case "end":
            proto.EndLinkMode();
            Console.WriteLine("✅ PC-Link mode terminato.");
            break;

        default:
            Console.WriteLine($"Comando sconosciuto: {cmd}");
            return 1;
    }
}
catch (Exception ex)
{
    Console.WriteLine($"❌ Errore: {ex.Message}");
    return 1;
}

return 0;
// patch placeholder
