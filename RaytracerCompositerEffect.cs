using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Godot;
using Godot.Collections;
using Array = Godot.Collections.Array;

public struct MeshGeometryData {
    public Vector3[] Vertices;
    public int[] Indices;
    public Transform3D GlobalTransform;
    public uint InstanceId;
    public bool IsTransparent;
    //maetrial data
    public Vector4 color;
    public Vector4 normalRoughness;
    public Vector4 albedoMetallic;
}

[Tool]
[GlobalClass]
public partial class RaytracerCompositerEffect : CompositorEffect {
    private RenderingDevice _rd = RenderingServer.GetRenderingDevice();

    [Export(PropertyHint.File)] string _computeShader;
    

    Rid _normRoughTex;
    Rid _depthTex;
    Rid _transFrameBuff;
    Rid _colorTex;

    Rid _gBuffShader;
    Rid _gBuffPipeline;
    Rid _gBuffComputeShader;
    Rid _gBuffComputePipeline;

    public Texture2Drd ReflectionTextureOutput;

    public RaytracerCompositerEffect() {
        EffectCallbackType = EffectCallbackTypeEnum.PostOpaque;
    }

    List<RaytracedMeshInstance> _raytracedMeshInstances = new List<RaytracedMeshInstance>();
    Rid _tlasId;
    
    public void SetSceneGeometry(List<RaytracedMeshInstance> geometryList) {
        _raytracedMeshInstances = geometryList;
        
        
        List<(Rid blas, Transform3D transform, uint instanceId)> blasTransforms = new List<(Rid blas, Transform3D transform, uint instanceId)>();
        foreach (var mesh in _raytracedMeshInstances) {
            var meshData = mesh.GetMeshData();
            Rid blas = CreateBlas(mesh);
            blasTransforms.Add( new ValueTuple<Rid, Transform3D, uint>(blas, mesh.GlobalTransform, meshData.InstanceId) );
        }
        
        _tlasId = CreateTlas(blasTransforms);
    }

    
    Rid CreateBlas(MeshInstance3D mesh) {

        var meshSurface = mesh.Mesh.SurfaceGetArrays(0);

        Vector3[] vertices = (Vector3[])meshSurface[(int)Mesh.ArrayType.Vertex];
        int[] indices = (int[])meshSurface[(int)Mesh.ArrayType.Index];

        ReadOnlySpan<byte> vertexBytes = MemoryMarshal.AsBytes(vertices.AsSpan());
        ReadOnlySpan<byte> indexBytes = MemoryMarshal.AsBytes(indices.AsSpan());

        Rid vertexBuffer = _rd.VertexBufferCreate((uint)vertexBytes.Length, vertexBytes, RenderingDevice.BufferCreationBits.AccelerationStructureBuildInputReadOnlyBit);
        Rid indexBuffer = _rd.IndexBufferCreate((uint)indices.Length, RenderingDevice.IndexBufferFormat.Uint32, indexBytes,false);

        var accelGeometry = new RDAccelerationStructureGeometry()
        {
            VertexBuffer = vertexBuffer,
            VertexOffset = 0,
            VertexCount = (uint)vertices.Length,
            VertexStride = (uint)Marshal.SizeOf<Vector3>(),
            VertexFormat = RenderingDevice.DataFormat.R32G32B32Sfloat,

            IndexBuffer = indexBuffer,
            IndexOffset = 0,
            IndexCount = (uint)indices.Length,
            Flags = RenderingDevice.AccelerationStructureGeometryFlagBits.OpaqueBit,

        };
        var blas = _rd.BlasCreate([accelGeometry], RenderingDevice.AccelerationStructureFlagBits.PreferFastTraceBit);

        var err = _rd.BlasBuild(blas);
        if (err != Error.Ok) {
            GD.PrintErr("Blas build error: ", err);
        }

      //  _rd.FreeRid(vertexBuffer);
       // _rd.FreeRid(indexBuffer);
        return blas;
    }

    
    Rid CreateTlas(IReadOnlyList<(Rid blas, Transform3D transform, uint instanceId)> blasTransforms) {
        GD.Print("Creating tlas with ", blasTransforms.Count, " instances");
        var rdInstances = new Array<RDAccelerationStructureInstance>();
        int id = 0;
        foreach (var item in blasTransforms) {
            rdInstances.Add(new RDAccelerationStructureInstance()
            {
                Blas = item.blas,
                Transform = item.transform,
                Id = (uint)id,
                Mask = 0xFF,
                Flags = RenderingDevice.AccelerationStructureInstanceFlagBits.TriangleFacingCullDisableBit,
                HitSbtRange = 1
            });
            id++;
        }

        var tlas = _rd.TlasCreate(10,
            RenderingDevice.AccelerationStructureFlagBits.PreferFastTraceBit | RenderingDevice.AccelerationStructureFlagBits.AllowUpdateBit
        );

        var err = _rd.TlasBuild(tlas, rdInstances);
        if (err != Error.Ok) {
            GD.PrintErr("Tlas build error: ", err);
        }
        return tlas;
    }

    void GetDataToCompute(RenderSceneBuffersRD buffers) {
        Rid depth = buffers.GetDepthTexture();
        Rid normalRoughness = buffers.GetTexture("forward_clustered", "normal_roughness");
        
        //_rd.UniformBufferCreate( )
        
    }

    Array<RDUniform>  SetUniforms() {

        Array<RDUniform> uniforms = new Array<RDUniform>();
     
       
        
        RDUniform normRough = new RDUniform();
        normRough.SetUniformType( RenderingDevice.UniformType.Texture);
        normRough.Binding = 1;
        normRough.AddId( _normRoughTex);
        
        uniforms.Add(normRough);
        
        RDUniform depth = new RDUniform();
        depth.SetUniformType( RenderingDevice.UniformType.Texture);
        depth.Binding = 2;
        depth.AddId( _depthTex);
        
        uniforms.Add(depth);
        
        RDUniform color = new RDUniform();
        color.SetUniformType( RenderingDevice.UniformType.Image);
        color.Binding = 0;
        color.AddId(_colorTex);
        
        uniforms.Add(color);
         
        RDUniform tlas = new RDUniform();
        tlas.SetUniformType( RenderingDevice.UniformType.AccelerationStructure);
        tlas.Binding = 3;
        tlas.AddId( _tlasId);
        
        uniforms.Add(tlas);
        
        return uniforms;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct PushConstants {
        public Vector4 col0;
        public Vector4 col1;
        public Vector4 col2;
        public Vector4 col3;

        public Vector4 ctow0;
        public Vector4 ctow1;
        public Vector4 ctow2;
        public Vector4 ctow3;
        
    }
    
    public override void _RenderCallback(int effectCallbackType, RenderData renderData) {
        if (effectCallbackType != (int)EffectCallbackType)
            return;

        if (_rd == null) {
            _rd = RenderingServer.GetRenderingDevice();
            if (_rd == null) {
                GD.PrintErr("RenderingDevice is null");
                return;   
            }
        }
        if (!_tlasId.IsValid) return;

        var sceneBuffers = renderData.GetRenderSceneBuffers() as RenderSceneBuffersRD;
        var sceneData = renderData.GetRenderSceneData() as RenderSceneDataRD;

        if (sceneBuffers == null || sceneData == null) {
            
            GD.PrintErr("scene buffer is null");
            return;
        }

        Vector2I size = sceneBuffers.GetInternalSize();
        if (size.X == 0 || size.Y == 0) {
            
            GD.PrintErr(" is screen on?");
            return;
        }

        var projMat = sceneData.GetCamProjection();
        var viewMat = sceneData.GetCamTransform();
        
        var invViewProj = new Projection(viewMat) * projMat.Inverse();
        
        _depthTex = sceneBuffers.GetDepthTexture();
        _normRoughTex = sceneBuffers.GetTexture("forward_clustered", "normal_roughness");
        _colorTex = sceneBuffers.GetColorLayer(0);
        
        var camToWorld = new Projection(sceneData.GetCamTransform());
        
        
        var uniforms = SetUniforms();
        
        PushConstants pc = new PushConstants
        {
            col0 =  invViewProj.X,
            col1 =  invViewProj.Y,
            col2 =  invViewProj.Z,
            col3 = invViewProj.W,
            
            ctow0 = camToWorld.X,
            ctow1 = camToWorld.Y,
            ctow2 = camToWorld.Z,
            ctow3 = camToWorld.W
        };


        var pcAsBytes = MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref pc, 1)).ToArray();
        
        
        
        var computeShader = GD.Load<RDShaderFile>(_computeShader);
        var computeSpirV = computeShader.GetSpirV();
        if (!string.IsNullOrEmpty(computeSpirV.CompileErrorCompute))
        {
            GD.PrintErr("Shader compile error:\n", computeSpirV.CompileErrorCompute);
        }
        
        Rid shader = _rd.ShaderCreateFromSpirV(computeSpirV);
        //create a compute pipeline
        Rid computePipeline = _rd.ComputePipelineCreate(shader);
        long computePass = _rd.ComputeListBegin();
        _rd.ComputeListBindComputePipeline( computePass, computePipeline);
        Rid uniformSet = _rd.UniformSetCreate(uniforms, shader, 0);
        _rd.ComputeListBindUniformSet( computePass, uniformSet,0);
        _rd.ComputeListSetPushConstant(computePass, pcAsBytes, (uint)pcAsBytes.Length);
        _rd.ComputeListDispatch( computePass, (uint)size.X, (uint)size.Y, 1);
        _rd.ComputeListEnd();
        


    }


    void TransparentGBufferPass(RenderSceneDataRD sceneData) {
        var drawList = _rd.DrawListBegin(_transFrameBuff, RenderingDevice.DrawFlags.ClearColor0);

        _rd.DrawListBindRenderPipeline(drawList, _gBuffPipeline);
        _rd.DrawListBindVertexArray(drawList, _gBuffShader);


    }
}

public static class SceneTreeHelper {
    public static List<RaytracedMeshInstance> FindAllRaytracedMeshes(bool onlyInsideTree = true) {
        var results = new List<RaytracedMeshInstance>();
        var tree = Engine.GetMainLoop() as SceneTree;
        Node root = tree?.CurrentScene ?? tree?.Root;
        if (root == null) {
            return results;
        }

        CollectRecursive(root, results, onlyInsideTree);
        return results;
    }

    private static void CollectRecursive(Node node, List<RaytracedMeshInstance> results, bool onlyInsideTree) {
        if (node is RaytracedMeshInstance rtMesh && (!onlyInsideTree || rtMesh.IsInsideTree())) {
            results.Add(rtMesh);
        }

        foreach (Node child in node.GetChildren()) {
            CollectRecursive(child, results, onlyInsideTree);
        }
    }
}
