using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

internal static class DesktopBoundary
{
    private const string Assembly = "Luna.Devices.Moondrop";
    private const string Backend = Assembly + ".LiveBackend";
    private const string Profiles = Assembly + ".SoundProfiles";

    // Inspect the built desktop client without loading it or opening any device.
    public static void Check(string path)
    {
        using var file = File.OpenRead(path);
        using var pe = new PEReader(file);
        var metadata = pe.GetMetadataReader();

        // Full name of a type imported from the device assembly, otherwise null. Nested types included.
        string? Imported(TypeReferenceHandle handle)
        {
            var type = metadata.GetTypeReference(handle);
            if (type.ResolutionScope.Kind == HandleKind.TypeReference)
                return Imported((TypeReferenceHandle)type.ResolutionScope) is { } outer
                    ? outer + "+" + metadata.GetString(type.Name) : null;
            if (type.ResolutionScope.Kind != HandleKind.AssemblyReference ||
                metadata.GetString(metadata.GetAssemblyReference((AssemblyReferenceHandle)type.ResolutionScope).Name) != Assembly)
                return null;
            return metadata.GetString(type.Namespace) + "." + metadata.GetString(type.Name);
        }

        static bool Math(string type) => type.StartsWith(Assembly + ".Audio.", StringComparison.Ordinal);
        static InvalidOperationException Unexpected(string name) =>
            new("Unexpected direct hardware API in desktop build: " + name);

        foreach (var handle in metadata.TypeReferences)
            if (Imported(handle) is { } type && type != Backend && type != Profiles && !Math(type))
                throw Unexpected(type);

        bool constructorFound = false;
        foreach (var handle in metadata.MemberReferences)
        {
            var member = metadata.GetMemberReference(handle);
            if (member.Parent.Kind != HandleKind.TypeReference) continue;
            if (Imported((TypeReferenceHandle)member.Parent) is not { } type || Math(type)) continue;

            string name = metadata.GetString(member.Name);
            var signature = metadata.GetBlobReader(member.Signature);
            var header = signature.ReadSignatureHeader();
            bool method = header.Kind == SignatureKind.Method && !header.IsGeneric;
            if (method && type == Backend && name == ".ctor" && header.IsInstance && signature.ReadCompressedInteger() == 0)
                constructorFound = true;
            else if (!method || type != Profiles || header.IsInstance || name is not ("Export" or "Import" or "Normalize" or
                "Peak" or "AutoPreamp" or "Loudness"))
                throw Unexpected(type + "." + name);
        }

        if (!constructorFound) throw new InvalidOperationException("Missing live headset backend.");
        Console.WriteLine("PASS desktop uses only the live backend constructor, profile conversion and preview math.");
    }
}
