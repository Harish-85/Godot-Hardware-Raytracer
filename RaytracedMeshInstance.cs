using System;
using System.Runtime.InteropServices;
using Godot;


[GlobalClass]
public partial class RaytracedMeshInstance : MeshInstance3D {
    [Export(PropertyHint.File, "*.glsl")]
    private string _raytracedShader;

    public override void _Ready() {
        
    }

    public MeshGeometryData GetMeshData() {
        var meshSurface = Mesh.SurfaceGetArrays(0);
        Vector3[] vertices = (Vector3[])meshSurface[(int)Mesh.ArrayType.Vertex];
        int[] indices = (int[])meshSurface[(int)Mesh.ArrayType.Index];
        
      //  ReadOnlySpan<byte> vertexBytes = MemoryMarshal.AsBytes( vertices.AsSpan());
      //  ReadOnlySpan<byte> indexBytes = MemoryMarshal.AsBytes( indices.AsSpan());

      var currentMaterial = GetActiveMaterial(0) as StandardMaterial3D;
        

        MeshGeometryData geometryData = new MeshGeometryData()
        {
            GlobalTransform = Transform,
            Vertices = vertices,
            Indices = indices,
            IsTransparent = true,
            InstanceId = (uint)Mesh.GetInstanceId(),
            
            
            color =  new Vector4(currentMaterial.AlbedoColor.R,currentMaterial.AlbedoColor.G,
            currentMaterial.AlbedoColor.B,currentMaterial.AlbedoColor.A),
            
        };
        
        return geometryData;
    }

    public RDShaderSpirV GetCompiledShader() {
        var shaderFile = GD.Load<RDShaderFile>(_raytracedShader);

        RDShaderSpirV spirV = shaderFile.GetSpirV();
        
        return spirV;
    }
}
