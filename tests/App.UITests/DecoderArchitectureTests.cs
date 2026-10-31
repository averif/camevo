using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace WheelConvt.App.UITests;

/// <summary>
/// Phase 2 T9 (PHASE2_PLAN.md section 2): the app never decodes an image itself. Read from WheelConvt.dll's
/// own metadata (nothing is loaded): it references no type from an image library or WPF image decoder,
/// calls no GDI+ entry point that reads a picture (the tray icon only draws a new 32 × 32 bitmap), and from
/// the engine assembly uses only declarations (data). Pictures reach the app only as raw pixels from the
/// sandboxed worker.
/// </summary>
public class DecoderArchitectureTests
{
    /// <summary>WPF types whose only purpose is decoding encoded images.</summary>
    private static readonly string[] DecoderTypes =
    [
        "System.Windows.Media.Imaging.BitmapDecoder",
        "System.Windows.Media.Imaging.BitmapImage",
        "System.Windows.Media.Imaging.BitmapFrame",
        "System.Windows.Media.Imaging.JpegBitmapDecoder",
        "System.Windows.Media.Imaging.PngBitmapDecoder",
        "System.Windows.Media.Imaging.TiffBitmapDecoder",
        "System.Windows.Media.Imaging.BmpBitmapDecoder",
        "System.Windows.Media.Imaging.GifBitmapDecoder",
        "System.Windows.Media.Imaging.WmpBitmapDecoder",
        "System.Windows.Media.Imaging.LateBoundBitmapDecoder",
    ];

    private static readonly string[] ImageLibraries = ["Magick.NET-Q16-AnyCPU", "Magick.NET.Core", "NetVips"];

    /// <summary>The engine types the app may use: the capability matrix's conversion pairs and the tool
    /// declarations, both plain data.</summary>
    private static readonly string[] EngineDeclarations = ["WheelConvt.Engines.Images.ImagePairs", "WheelConvt.Engines.Images.ImageToolDeclarations"];

    private static MetadataReader Read(out PEReader pe)
    {
        var app = Path.Combine(AppContext.BaseDirectory, "WheelConvt.dll");
        Assert.True(File.Exists(app), "the app assembly is not next to the tests");
        pe = new PEReader(File.OpenRead(app));
        return pe.GetMetadataReader();
    }

    private static (string Assembly, string Type) Describe(MetadataReader md, TypeReferenceHandle handle)
    {
        var t = md.GetTypeReference(handle);
        var scope = t.ResolutionScope;
        while (scope.Kind == HandleKind.TypeReference)
        {
            scope = md.GetTypeReference((TypeReferenceHandle)scope).ResolutionScope; // nested type: its outer type's assembly
        }

        var assembly = scope.Kind == HandleKind.AssemblyReference ? md.GetString(md.GetAssemblyReference((AssemblyReferenceHandle)scope).Name) : "(this)";
        return (assembly, md.GetString(t.Namespace) + "." + md.GetString(t.Name));
    }

    private static List<(string Assembly, string Type)> ReferencedTypes()
    {
        var md = Read(out var pe);
        using (pe)
        {
            return [.. md.TypeReferences.Select(h => Describe(md, h))];
        }
    }

    /// <summary>Every member the app calls on a type, with the parameter types of constructors.</summary>
    private static List<(string Type, string Member, string[] Parameters)> MemberReferences()
    {
        var md = Read(out var pe);
        using (pe)
        {
            var result = new List<(string, string, string[])>();
            foreach (var handle in md.MemberReferences)
            {
                var m = md.GetMemberReference(handle);
                if (m.Parent.Kind != HandleKind.TypeReference || m.GetKind() != MemberReferenceKind.Method)
                {
                    continue;
                }

                var type = Describe(md, (TypeReferenceHandle)m.Parent).Type;
                var signature = m.DecodeMethodSignature(new TypeNames(md), genericContext: null);
                result.Add((type, md.GetString(m.Name), [.. signature.ParameterTypes]));
            }

            return result;
        }
    }

    [Fact]
    public void The_app_references_no_image_library_or_wpf_decoder()
    {
        var types = ReferencedTypes();
        Assert.Contains(types, t => t.Type == "System.Windows.Media.Imaging.WriteableBitmap"); // the scan sees WPF imaging types
        Assert.Empty(types.Where(t => DecoderTypes.Contains(t.Type)));
        Assert.Empty(types.Where(t => ImageLibraries.Contains(t.Assembly)));
    }

    [Fact]
    public void Gdi_plus_is_only_used_to_draw_never_to_read_a_picture()
    {
        var members = MemberReferences().Where(m => m.Type is "System.Drawing.Image" or "System.Drawing.Bitmap").ToList();
        Assert.Empty(members.Where(m => m.Member is "FromFile" or "FromStream" or "FromHbitmap"));
        Assert.All(
            members.Where(m => m.Type == "System.Drawing.Bitmap" && m.Member == ".ctor"),
            m => Assert.Equal(["System.Int32", "System.Int32"], m.Parameters)); // a new blank bitmap of a size
    }

    [Fact]
    public void From_the_engine_the_app_uses_only_declarations()
    {
        var engine = ReferencedTypes().Where(t => t.Assembly == "WheelConvt.Engines.Images").Select(t => t.Type).Distinct().Order().ToList();
        Assert.Equal(EngineDeclarations, engine);
    }

    /// <summary>Names parameter types well enough to tell an (int, int) constructor from a stream or path.</summary>
    private sealed class TypeNames(MetadataReader md) : ISignatureTypeProvider<string, object?>
    {
        public string GetPrimitiveType(PrimitiveTypeCode typeCode) => "System." + typeCode;

        public string GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind)
        {
            var d = reader.GetTypeDefinition(handle);
            return reader.GetString(d.Namespace) + "." + reader.GetString(d.Name);
        }

        public string GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind) => Describe(md, handle).Type;

        public string GetTypeFromSpecification(MetadataReader reader, object? genericContext, TypeSpecificationHandle handle, byte rawTypeKind) => "spec";

        public string GetSZArrayType(string elementType) => elementType + "[]";

        public string GetArrayType(string elementType, ArrayShape shape) => elementType + "[,]";

        public string GetByReferenceType(string elementType) => elementType + "&";

        public string GetPointerType(string elementType) => elementType + "*";

        public string GetGenericInstantiation(string genericType, System.Collections.Immutable.ImmutableArray<string> typeArguments) => genericType + "<>";

        public string GetGenericMethodParameter(object? genericContext, int index) => "!!" + index;

        public string GetGenericTypeParameter(object? genericContext, int index) => "!" + index;

        public string GetModifiedType(string modifier, string unmodifiedType, bool isRequired) => unmodifiedType;

        public string GetPinnedType(string elementType) => elementType;

        public string GetFunctionPointerType(MethodSignature<string> signature) => "fnptr";
    }
}
