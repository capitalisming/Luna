using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

internal static class DesktopBoundary
{
    // Inspect the built desktop client without loading it or opening any device.
    public static void Check(string path)
    {
        using var file = File.OpenRead(path);
        using var pe = new PEReader(file);
        var metadata = pe.GetMetadataReader();
        bool constructorFound = false;
        foreach (var handle in metadata.MemberReferences)
        {
            var member = metadata.GetMemberReference(handle);
            if (member.Parent.Kind != HandleKind.TypeReference) continue;
            var type = metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
            if (type.ResolutionScope.Kind != HandleKind.AssemblyReference) continue;
            var assembly = metadata.GetAssemblyReference((AssemblyReferenceHandle)type.ResolutionScope);
            if (metadata.GetString(assembly.Name) != "Luna.Devices.Moondrop") continue;

            string name = metadata.GetString(type.Namespace) + "." + metadata.GetString(type.Name)
                + "." + metadata.GetString(member.Name);
            var signature = metadata.GetBlobReader(member.Signature);
            var header = signature.ReadSignatureHeader();
            if (name != "Luna.Devices.Moondrop.MoondropBackend..ctor" ||
                header.Kind != SignatureKind.Method || !header.IsInstance || header.IsGeneric ||
                signature.ReadCompressedInteger() != 0)
                throw new InvalidOperationException("Unexpected direct hardware API in desktop build: " + name);
            constructorFound = true;
        }

        if (!constructorFound) throw new InvalidOperationException("Missing passive discovery backend.");
        Console.WriteLine("PASS desktop references only the passive MoondropBackend constructor.");
    }
}
