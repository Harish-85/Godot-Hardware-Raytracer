using Godot;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Godot.Collections;
using Godot.NativeInterop;
using Array = System.Array;



[Tool]
[GlobalClass]
public partial class RaytracerMeshes : Node
{
    public static RaytracerMeshes Instance;
    
    public override void _EnterTree() {
        Instance = this;
        RenderingServer.FramePreDraw += OnFramePreDraw;
    }

    public override void _ExitTree() {
        if( Instance == this) Instance = null;
        RenderingServer.FramePreDraw -= OnFramePreDraw;
    }

    void OnFramePreDraw() {
        
    }

    public struct MaterialParams {
        public Vector3 Albedo;
        public Rid AlbedoMap;
        public float Metallic;
        public Rid MetallicMap;
        public float Roughness;
        public Rid RoughnessMap;
        public Rid NormalMap;
    }

    //TODO: need to add some kind of duplicate handling but that seems like it will be fuckign annoying
    public struct MeshInstanceData {
        public Vector3[] Vertices;
        public int[] Indices;
        public Vector2[] Uvs;
        public Transform3D GlobalTransform;
        public MaterialParams MaterialParams;
    }

    List<MeshInstanceData> _meshInstances = new List<MeshInstanceData>();

    MeshInstanceData[] ConstructMeshInstanceData(MeshInstance3D mesh) {
        
        MeshInstanceData[] data = new MeshInstanceData[mesh.Mesh.GetSurfaceCount()];
        var surfCount = mesh.Mesh.GetSurfaceCount();
        for (int i  = 0; i  < surfCount; i ++) {
            
            var meshSurface = mesh.Mesh.SurfaceGetArrays(i);
            Vector3[] vertices = (Vector3[])meshSurface[(int)Mesh.ArrayType.Vertex];
            int[] indices = (int[])meshSurface[(int)Mesh.ArrayType.Index];

                if ( indices.Length == 0)
                {
                    // CSG meshes dont have index buff apparently
                    indices = new int[vertices.Length];
                    for (int j = 0; j < vertices.Length; j++)
                        indices[j] = j;
                }
            
            
            Vector2[] uvs = (Vector2[])meshSurface[(int)Mesh.ArrayType.TexUV];
            Transform3D transform = mesh.GlobalTransform;
            
            var material = mesh.GetActiveMaterial(i) as StandardMaterial3D;
            MaterialParams materialParams = new MaterialParams();

            
            //check if the abledo tex is there else end the white texture
            Rid albedoTexture;
            if (material == null || material.AlbedoTexture == null) {
                materialParams.Albedo = new Vector3(1,1,1);
                albedoTexture = RenderingServer.TextureGetRdTexture(RenderingServer.GetWhiteTexture());
            } else {
                albedoTexture = RenderingServer.TextureGetRdTexture( material.AlbedoTexture.GetRid());
            }
            if (material != null) {
                materialParams.Albedo = new Vector3(material.AlbedoColor.R, material.AlbedoColor.G, material.AlbedoColor.B);
                
            }
            materialParams.AlbedoMap = albedoTexture;

            Rid roughnessTexture;
            if (material == null || material.RoughnessTexture == null) {
                roughnessTexture = RenderingServer.TextureGetRdTexture(RenderingServer.GetWhiteTexture());
                materialParams.Roughness = 1;
            } else {
                roughnessTexture = RenderingServer.TextureGetRdTexture( material.RoughnessTexture.GetRid());
                materialParams.Roughness = material.Roughness;
            }
            materialParams.RoughnessMap = roughnessTexture;
            
            Rid metallicTexture;
            if (material == null || material.MetallicTexture == null) {
                metallicTexture = RenderingServer.TextureGetRdTexture(RenderingServer.GetWhiteTexture());
                materialParams.Metallic = 0;
            } else {
                metallicTexture = RenderingServer.TextureGetRdTexture( material.MetallicTexture.GetRid());
                materialParams.Metallic = material.Metallic;
                
            }
            materialParams.MetallicMap = metallicTexture;

            data[i] = new MeshInstanceData
            {
                Vertices = vertices,
                Indices = indices,
                Uvs = uvs,
                GlobalTransform = transform,
                MaterialParams = materialParams,
            };
        }
        
        return data;
    }
    
    public bool FetchAllMeshInstances(out MeshInstanceData[] meshInstances) {
        
        var root = GetTree().Root;
        
        if (root == null) {
            GD.PrintErr("Scene root is null");
            meshInstances = null;
            return false;
        }
        
        var allMeshes = root.FindChildren("*", "MeshInstance3D", true, false);

        if (allMeshes.Count == 0) {
            meshInstances = null;
            return false;
        }
        
        GD.Print($"Found {allMeshes.Count} Meshes for raytracing");
        _meshInstances.Clear();
        foreach (var node  in allMeshes) {
            _meshInstances.AddRange( ConstructMeshInstanceData(node as MeshInstance3D));
        }
        meshInstances = _meshInstances.ToArray();
        return true;
    }
}
