using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using CaelithasEngine.Core.Assets;

namespace CaelithasEngine.Rendering.Shaders;

// The bytes of the shader compiler's Asset Cache entries, little-endian. The Asset Cache already checks each entry's
// length and content hash, so a parse failure here means a format from another version: the caller treats it as a
// miss. Bump FormatVersion when a layout changes.
//   include list: version u16, then the files Slang read and the files it looked for but no source had, each as
//     count u16 and per file a name (u16 length, UTF-8)
//   compiled shader: version u16, SPIR-V (i32 length, bytes), entry point count u16, per entry point: name, stage u8,
//     group size 3 x i32; binding count u16, per binding: set i32, binding i32, kind u8, count i32; push bytes i32
//   permutation table: version u16, count i32, per request: module, entry point count u16 and names, define count u16
//     and per define name and value, then the float mode u8
internal static class ShaderCacheFormat
{
    private const ushort FormatVersion = 4;

    public static byte[] WriteIncludes(ShaderFiles files)
    {
        var writer = new Writer();
        writer.U16(FormatVersion);
        writer.U16(checked((ushort)files.Read.Length));
        foreach (var (name, _) in files.Read)
        {
            writer.Text(name.Value);
        }

        writer.U16(checked((ushort)files.Missing.Length));
        foreach (var name in files.Missing)
        {
            writer.Text(name.Value);
        }

        return writer.ToArray();
    }

    public static bool TryReadIncludes(byte[] bytes, out ImmutableArray<AssetName> found, out ImmutableArray<AssetName> missing)
    {
        found = [];
        missing = [];
        var reader = new Reader(bytes);
        if (!reader.U16(out var version) || version != FormatVersion || !TryReadNames(ref reader, out found) || !TryReadNames(ref reader, out missing))
        {
            return false;
        }

        return reader.AtEnd;
    }

    public static byte[] WriteShader(byte[] spirv, ShaderLayout layout)
    {
        var writer = new Writer();
        writer.U16(FormatVersion);
        writer.I32(spirv.Length);
        writer.Bytes(spirv);
        writer.U16(checked((ushort)layout.EntryPoints.Length));
        foreach (var entryPoint in layout.EntryPoints)
        {
            writer.Text(entryPoint.Name);
            writer.U8((byte)entryPoint.Stage);
            writer.I32(entryPoint.GroupSizeX);
            writer.I32(entryPoint.GroupSizeY);
            writer.I32(entryPoint.GroupSizeZ);
        }

        writer.U16(checked((ushort)layout.Bindings.Length));
        foreach (var binding in layout.Bindings)
        {
            writer.I32(binding.Set);
            writer.I32(binding.Binding);
            writer.U8((byte)binding.Kind);
            writer.I32(binding.Count);
        }

        writer.I32(layout.PushConstantBytes);
        return writer.ToArray();
    }

    public static bool TryReadShader(byte[] bytes, ShaderRequest request, [NotNullWhen(true)] out byte[]? spirv, [NotNullWhen(true)] out ShaderLayout? layout)
    {
        spirv = null;
        layout = null;
        var reader = new Reader(bytes);
        if (!reader.U16(out var version) || version != FormatVersion || !reader.I32(out var spirvLength) || !reader.Bytes(spirvLength, out var code)
            || code.Length == 0 || !reader.U16(out var entryCount) || entryCount != request.EntryPoints.Length)
        {
            return false;
        }

        var entryPoints = ImmutableArray.CreateBuilder<ShaderEntryPoint>(entryCount);
        for (var i = 0; i < entryCount; i++)
        {
            if (!reader.Text(out var name) || name != request.EntryPoints[i] || !reader.U8(out var stage) || !Enum.IsDefined((ShaderStage)stage)
                || !reader.I32(out var x) || !reader.I32(out var y) || !reader.I32(out var z))
            {
                return false;
            }

            entryPoints.Add(new ShaderEntryPoint(name, (ShaderStage)stage, x, y, z));
        }

        if (!reader.U16(out var bindingCount))
        {
            return false;
        }

        var bindings = ImmutableArray.CreateBuilder<ShaderBinding>(bindingCount);
        for (var i = 0; i < bindingCount; i++)
        {
            if (!reader.I32(out var set) || !reader.I32(out var binding) || !reader.U8(out var kind) || !Enum.IsDefined((ShaderDescriptorKind)kind)
                || !reader.I32(out var count))
            {
                return false;
            }

            bindings.Add(new ShaderBinding(set, binding, (ShaderDescriptorKind)kind, count));
        }

        if (!reader.I32(out var pushConstantBytes) || !reader.AtEnd)
        {
            return false;
        }

        spirv = code;
        layout = new ShaderLayout(entryPoints.MoveToImmutable(), bindings.MoveToImmutable(), pushConstantBytes);
        return true;
    }

    public static byte[] WritePermutations(IEnumerable<ShaderRequest> requests)
    {
        var sorted = requests.OrderBy(request => request.ToString(), StringComparer.Ordinal).ToArray();
        var writer = new Writer();
        writer.U16(FormatVersion);
        writer.I32(sorted.Length);
        foreach (var request in sorted)
        {
            writer.Text(request.Module.Value);
            writer.U16(checked((ushort)request.EntryPoints.Length));
            foreach (var entryPoint in request.EntryPoints)
            {
                writer.Text(entryPoint);
            }

            writer.U16(checked((ushort)request.Defines.Length));
            foreach (var define in request.Defines)
            {
                writer.Text(define.Name);
                writer.Text(define.Value);
            }

            writer.U8((byte)request.Floats);
            writer.U16(checked((ushort)request.Links.Length));
            foreach (var link in request.Links)
            {
                writer.Text(link.Value);
            }
        }

        return writer.ToArray();
    }

    public static bool TryReadPermutations(byte[] bytes, out ImmutableArray<ShaderRequest> requests)
    {
        requests = [];
        var reader = new Reader(bytes);
        if (!reader.U16(out var version) || version != FormatVersion || !reader.I32(out var count) || count < 0)
        {
            return false;
        }

        var result = ImmutableArray.CreateBuilder<ShaderRequest>();
        for (var i = 0; i < count; i++)
        {
            if (!reader.Text(out var module) || !AssetName.TryParse(module, out _) || !reader.U16(out var entryCount) || entryCount == 0)
            {
                return false;
            }

            var entryPoints = new string[entryCount];
            for (var e = 0; e < entryCount; e++)
            {
                if (!reader.Text(out var entryPoint) || entryPoint.Length == 0)
                {
                    return false;
                }

                entryPoints[e] = entryPoint;
            }

            if (!reader.U16(out var defineCount))
            {
                return false;
            }

            var defines = ImmutableArray.CreateBuilder<ShaderDefine>(defineCount);
            for (var d = 0; d < defineCount; d++)
            {
                if (!reader.Text(out var name) || name.Length == 0 || !reader.Text(out var value))
                {
                    return false;
                }

                defines.Add(new ShaderDefine(name, value));
            }

            if (!reader.U8(out var floats) || floats > (byte)ShaderFloats.PreciseKeepDenormals || !reader.U16(out var linkCount))
            {
                return false;
            }

            var links = ImmutableArray.CreateBuilder<AssetName>(linkCount);
            for (var l = 0; l < linkCount; l++)
            {
                if (!reader.Text(out var link) || !AssetName.TryParse(link, out var linkName))
                {
                    return false;
                }

                links.Add(linkName);
            }

            try
            {
                result.Add(new ShaderRequest(module, entryPoints) { Defines = defines.MoveToImmutable(), Floats = (ShaderFloats)floats, Links = links.MoveToImmutable() });
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        requests = result.ToImmutable();
        return reader.AtEnd;
    }

    private static bool TryReadNames(ref Reader reader, out ImmutableArray<AssetName> names)
    {
        names = [];
        if (!reader.U16(out var count))
        {
            return false;
        }

        var result = ImmutableArray.CreateBuilder<AssetName>(count);
        for (var i = 0; i < count; i++)
        {
            if (!reader.Text(out var text) || !AssetName.TryParse(text, out var name))
            {
                return false;
            }

            result.Add(name);
        }

        names = result.MoveToImmutable();
        return true;
    }

    private sealed class Writer
    {
        private readonly ArrayBufferWriter<byte> _buffer = new();

        public void U8(byte value) => _buffer.Write([value]);

        public void U16(ushort value)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(_buffer.GetSpan(2), value);
            _buffer.Advance(2);
        }

        public void I32(int value)
        {
            BinaryPrimitives.WriteInt32LittleEndian(_buffer.GetSpan(4), value);
            _buffer.Advance(4);
        }

        public void Bytes(ReadOnlySpan<byte> bytes) => _buffer.Write(bytes);

        public void Text(string text)
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            U16(checked((ushort)bytes.Length));
            _buffer.Write(bytes);
        }

        public byte[] ToArray() => _buffer.WrittenSpan.ToArray();
    }

    private ref struct Reader(ReadOnlySpan<byte> bytes)
    {
        private ReadOnlySpan<byte> _rest = bytes;

        public readonly bool AtEnd => _rest.IsEmpty;

        public bool U8(out byte value)
        {
            value = 0;
            if (_rest.IsEmpty)
            {
                return false;
            }

            value = _rest[0];
            _rest = _rest[1..];
            return true;
        }

        public bool U16(out ushort value)
        {
            value = 0;
            if (_rest.Length < 2)
            {
                return false;
            }

            value = BinaryPrimitives.ReadUInt16LittleEndian(_rest);
            _rest = _rest[2..];
            return true;
        }

        public bool I32(out int value)
        {
            value = 0;
            if (_rest.Length < 4)
            {
                return false;
            }

            value = BinaryPrimitives.ReadInt32LittleEndian(_rest);
            _rest = _rest[4..];
            return true;
        }

        public bool Bytes(int length, out byte[] value)
        {
            value = [];
            if (length < 0 || _rest.Length < length)
            {
                return false;
            }

            value = _rest[..length].ToArray();
            _rest = _rest[length..];
            return true;
        }

        public bool Text(out string value)
        {
            value = "";
            if (!U16(out var length) || _rest.Length < length)
            {
                return false;
            }

            value = Encoding.UTF8.GetString(_rest[..length]);
            _rest = _rest[length..];
            return true;
        }
    }
}
