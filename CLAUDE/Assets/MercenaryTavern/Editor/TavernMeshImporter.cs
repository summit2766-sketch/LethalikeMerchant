using System.IO;
using UnityEditor.AssetImporters;
using UnityEngine;
using UnityEngine.Rendering;

[ScriptedImporter(1, "innmesh")]
public sealed class TavernMeshImporter : ScriptedImporter
{
    public override void OnImportAsset(AssetImportContext context)
    {
        using var reader = new BinaryReader(File.OpenRead(context.assetPath));
        if (new string(reader.ReadChars(4)) != "INN1") throw new InvalidDataException("Unknown tavern mesh.");
        int count = reader.ReadInt32(), indexCount = reader.ReadInt32();
        if (count <= 0 || indexCount <= 0 || indexCount % 3 != 0 ||
            12L + count * 32L + indexCount * 4L != reader.BaseStream.Length)
            throw new InvalidDataException("Invalid tavern mesh size.");
        var positions = new Vector3[count];
        var normals = new Vector3[count];
        var uv = new Vector2[count];
        for (int i = 0; i < count; ++i)
        {
            positions[i] = ReadVector(reader);
            normals[i] = ReadVector(reader);
            uv[i] = new Vector2(reader.ReadSingle(), reader.ReadSingle());
        }
        var triangles = new int[indexCount];
        for (int i = 0; i < indexCount; ++i) triangles[i] = reader.ReadInt32();
        var mesh = new Mesh { name = Path.GetFileNameWithoutExtension(context.assetPath) };
        mesh.indexFormat = count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
        mesh.vertices = positions;
        mesh.normals = normals;
        mesh.uv = uv;
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateBounds();
        context.AddObjectToAsset("geometry", mesh);
        context.SetMainObject(mesh);
    }

    private static Vector3 ReadVector(BinaryReader reader) =>
        new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
}
