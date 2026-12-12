using UnityEngine;

// Editor and builds load the same imported Mesh. The renderer and colliders are scene objects.
[ExecuteAlways, DefaultExecutionOrder(-900)]
[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public sealed class TavernPart : MonoBehaviour
{
    [SerializeField] private string geometryName;
    private void OnEnable()
    {
        var filter = GetComponent<MeshFilter>();
        if (filter.sharedMesh || string.IsNullOrEmpty(geometryName)) return;
        var mesh = Resources.Load<Mesh>("TavernParts/" + geometryName);
        if (!mesh) { Debug.LogError("Missing interior mesh: " + geometryName, this); return; }
        filter.sharedMesh = mesh;
    }
}
