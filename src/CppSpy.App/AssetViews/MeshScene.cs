using System.Windows.Media.Media3D;

namespace CppSpy.App.AssetViews;

public sealed record MeshScene(Model3DGroup Solid, Model3DGroup? Painted, Model3DGroup? Wire, Model3DGroup? Normals, Model3DGroup Lights, Point3D Center, double Radius, int VertexCount, int TriangleCount, int SubMeshCount, int SkippedSubMeshes, string? Note = null);
