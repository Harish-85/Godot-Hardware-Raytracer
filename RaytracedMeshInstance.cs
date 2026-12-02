using System;
using System.Runtime.InteropServices;
using Godot;


[GlobalClass]
public partial class RaytracedMeshInstance : MeshInstance3D {
    bool _isDirty = true;
    
    Vector3 _lastPosition;
    Vector3 _lastScale;
    Vector3 _lastRotation;
    
    public override void _Ready() {
        _lastPosition = Position;
        _lastScale = Scale;
        _lastRotation = Rotation;
        
    }

    public bool ConsumeDirtyFlag() {

        bool changed = false;
        if (!ApproximatelyEqual(_lastPosition, Position)) {
            _lastPosition = Position;
            changed = true;
        }
        if( !ApproximatelyEqual(_lastScale, Scale)) {
            _lastScale = Scale;
            changed = true;
        }
        if (!ApproximatelyEqual(_lastRotation, Rotation)) {
            _lastRotation = Rotation;
            changed = true;
        }
        return changed;
    }

    private bool ApproximatelyEqual(Vector3 a, Vector3 b, float epsilon = 0.000001f) {
        
        return Mathf.IsEqualApprox( a.X,b.X,epsilon) && 
               Mathf.IsEqualApprox( a.Y,b.Y,epsilon) &&
               Mathf.IsEqualApprox( a.Z,b.Z,epsilon);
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


}
