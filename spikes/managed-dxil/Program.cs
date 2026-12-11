using System.Buffers.Binary;
using System.Text;
using Spike;

string cmd = args.Length > 0 ? args[0] : "help";
switch (cmd)
{
    case "parts":
        {
            var c = Container.Parse(File.ReadAllBytes(args[1]));
            foreach (var p in c.Parts) Console.WriteLine($"{p.FourCC} {p.Data.Length} bytes");
            break;
        }
    case "hash": // recompute the hash of a dxc-produced container and compare
        {
            var b = File.ReadAllBytes(args[1]);
            var mine = DxilHash.Compute(b.AsSpan(20));
            Console.WriteLine($"file {Convert.ToHexString(b.AsSpan(4, 16))}\nmine {Convert.ToHexString(mine)}\n{(b.AsSpan(4, 16).SequenceEqual(mine) ? "MATCH" : "DIFFERENT")}");
            break;
        }
    case "validate":
        {
            var (ok, msg, _) = DxcValidator.Validate(File.ReadAllBytes(args[1]));
            Console.WriteLine(ok ? "VALID" : "INVALID"); if (msg.Length > 0) Console.WriteLine(msg);
            break;
        }
    case "bcdump":
        {
            var c = Container.Parse(File.ReadAllBytes(args[1]));
            var dxil = c.Parts.First(p => p.FourCC == "DXIL").Data;
            int off = 8 + (int)BinaryPrimitives.ReadUInt32LittleEndian(dxil.AsSpan(16));
            Console.Write(BitstreamDump.Dump(dxil.AsSpan(off).ToArray()));
            break;
        }
    case "emit": // emit <name>: parse ref/<name>.ll with the text frontend, emit a container with our own writer, validate it, diff parts vs dxc's
        {
            string name = args[1]; Directory.CreateDirectory("out");
            var mod = TextIr.Parse(File.ReadAllText($"ref/{name}.ll"));
            var mine = DxilEmitter.Build(mod, s => Console.WriteLine("  [analysis] " + s));
            File.WriteAllBytes($"out/{name}.dxil", mine);
            var (ok, msg, _) = DxcValidator.Validate(mine);
            Console.WriteLine($"{name}: {(ok ? "VALID" : "INVALID")}  ({mine.Length} bytes)"); if (msg.Length > 0) Console.WriteLine(msg.Trim());
            var theirs = Container.Parse(File.ReadAllBytes($"ref/{name}.dxil")); var my = Container.Parse(mine);
            foreach (var cc in new[] { "SFI0", "ISG1", "OSG1", "PSV0" })
            {
                var a = theirs.Parts.FirstOrDefault(p => p.FourCC == cc).Data; var b = my.Parts.FirstOrDefault(p => p.FourCC == cc).Data;
                Console.WriteLine($"  {cc}: {(a != null && b != null && a.AsSpan().SequenceEqual(b) ? "identical to dxc" : $"DIFFERS (dxc {a?.Length}, ours {b?.Length})")}");
            }
            break;
        }
    case "gpu": // gpu hw|warp : run the corpus on a real D3D12 device, ours vs dxc's DXIL
        {
            bool warp = args.Length > 1 && args[1] == "warp";
            var g = Gpu.Create(warp);
            Console.WriteLine($"adapter: {g.AdapterName}");
            bool ok = ComputeTests.All(g);
            Console.WriteLine(ok ? "COMPUTE OK" : "COMPUTE FAILED");
            bool gok = GraphicsTests.All(g, warp ? "warp" : "hw");
            Console.WriteLine(gok ? "GRAPHICS OK" : "GRAPHICS FAILED");
            break;
        }
    default:
        Console.WriteLine("commands: parts|hash|validate|bcdump|emit|gpu");
        break;
}
