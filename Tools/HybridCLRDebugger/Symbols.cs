#:property PublishAot=false
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json;

if (args.Length != 2)
{
    Console.Error.WriteLine("Usage: dotnet run --file Symbols.cs -- <DLL directory> <UnityProject>");
    return 2;
}

try
{
    var report = new[] { Inspect("SampleLogic"), Inspect("SampleProtocol") };
    Console.WriteLine(JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
    return 0;
}
catch (Exception error) when (error is IOException or BadImageFormatException or InvalidDataException)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}

object Inspect(string name)
{
    using var dll = File.OpenRead(Path.Combine(args[0], name + ".dll"));
    using var pdb = File.OpenRead(Path.Combine(args[0], name + ".pdb"));
    using var pe = new PEReader(dll, PEStreamOptions.LeaveOpen);
    using var provider = MetadataReaderProvider.FromPortablePdbStream(pdb, MetadataStreamOptions.LeaveOpen);
    var md = pe.GetMetadataReader();
    var symbols = provider.GetMetadataReader();
    var id = new BlobContentId(symbols.DebugMetadataHeader!.Id);
    if (md.GetString(md.GetAssemblyDefinition().Name) != name ||
        !pe.ReadDebugDirectory().Any(e => e.Type == DebugDirectoryEntryType.CodeView &&
            e.Stamp == id.Stamp && pe.ReadCodeViewDebugDirectoryData(e).Guid == id.Guid))
        throw new InvalidDataException($"{name}: assembly or Portable PDB identity mismatch");

    var methods = new List<object>();
    if (name == "SampleLogic")
    {
        Map("SampleEntry.cs", "SampleEntry", "Entrance");
        Map("SampleEntry.cs", "SampleEntry", "RegisterSampleModule");
        Map("UI/Sample/SamplePanel.cs", "SamplePanel", "OnRefresh");
    }
    return new { name, mvid = md.GetGuid(md.GetModuleDefinition().Mvid), pdbId = id.Guid,
        stamp = id.Stamp, dllSha256 = Hash(dll), pdbSha256 = Hash(pdb), methods };

    void Map(string file, string type, string method)
    {
        string path = "Assets/Scripts/RuntimeModules/SampleLogic/" + file;
        foreach (var t in md.TypeDefinitions.Select(md.GetTypeDefinition))
        {
            if (md.GetString(t.Name) != type) continue;
            foreach (var handle in t.GetMethods())
            {
                if (md.GetString(md.GetMethodDefinition(handle).Name) != method) continue;
                var info = symbols.GetMethodDebugInformation(handle);
                var points = info.GetSequencePoints().Where(p => !p.IsHidden).ToArray();
                if (points.Length == 0) continue;
                var doc = symbols.GetDocument(points[0].Document);
                var source = symbols.GetString(doc.Name).Replace('\\', '/');
                if (source != path && !source.EndsWith("/" + path, StringComparison.OrdinalIgnoreCase)) continue;
                using var input = File.OpenRead(Path.Combine(args[1], path));
                var checksum = symbols.GetGuid(doc.HashAlgorithm).ToString() switch
                {
                    "8829d00f-11b8-4213-878b-770e8597ac16" => SHA256.HashData(input),
                    "ff1816ec-aa5e-4d10-87f7-6f4963833460" => SHA1.HashData(input),
                    _ => throw new InvalidDataException("Unknown source checksum: " + path)
                };
                if (!checksum.SequenceEqual(symbols.GetBlobBytes(doc.Hash)))
                    throw new InvalidDataException("Source checksum mismatch: " + path);
                methods.Add(new { path, method, checksum = Convert.ToHexString(checksum),
                    token = $"0x{MetadataTokens.GetToken(handle):X8}",
                    points = points.Where(p => p.Document == points[0].Document)
                        .Select(p => new { line = p.StartLine, il = p.Offset }).ToArray() });
                return;
            }
        }
        throw new InvalidDataException($"No visible sequence point: {type}.{method}");
    }
}

static string Hash(Stream stream)
{
    stream.Position = 0;
    return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
}
