using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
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
    public Rid AlbedoTexture;
    public Rid NormalTexture;
    public Rid RoughnessTexture;
}
[StructLayout(LayoutKind.Sequential)]
struct MeshData {
    public uint indexBuffOffset;
    public uint uvOffset;
    public float metallic, roughness;
    public Vector3 color;
    public uint padding;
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
        NeedsNormalRoughness = true;

    }
    
    
    class DeprectaedMeshInstanceData {
        MeshInstance3D meshInstance;
        
        private Vector3 _lastPosition;
        private Vector3 _lastScale;
        private Vector3 _lastRotation;
        
        private bool _blasNeedsUpdate = true;
        
        private static uint _instanceCount = 0;
        
        public uint InstanceId { get; }

        public DeprectaedMeshInstanceData(MeshInstance3D mesh) {
            this.meshInstance = mesh;
            InstanceId = _instanceCount++;
        }
        
        public Rid Blas { get; set; }

        public MeshInstance3D GetMesh {
            get => meshInstance;
        }

        public bool ConsumeDirtyTlasFlag() {

            bool changed = false;
            if (!ApproximatelyEqual(_lastPosition, meshInstance.Position)) {
                _lastPosition = meshInstance.Position;
                changed = true;
            }
            if( !ApproximatelyEqual(_lastScale, meshInstance.Scale)) {
                _lastScale = meshInstance.Scale;
                changed = true;
            }
            if (!ApproximatelyEqual(_lastRotation, meshInstance.Rotation)) {
                _lastRotation = meshInstance.Rotation;
                changed = true;
            }
            return changed;
        }

        public bool ConsumeDirtyBlasFlag() {
           bool changed = _blasNeedsUpdate;
           _blasNeedsUpdate = false;
           return changed;
        }
        
        private bool ApproximatelyEqual(Vector3 a, Vector3 b, float epsilon = 0.000001f) {
        
            return Mathf.IsEqualApprox( a.X,b.X,epsilon) && 
                   Mathf.IsEqualApprox( a.Y,b.Y,epsilon) &&
                   Mathf.IsEqualApprox( a.Z,b.Z,epsilon);
        }
    }

    Rid _tlasId;

    private bool _initialized = false;

    private Node GetSceneRoot() {
        if (Engine.IsEditorHint()) {
            return EditorInterface.Singleton.GetEditedSceneRoot();
        }
        
        var sceneTree = Engine.GetMainLoop() as SceneTree;

        return sceneTree?.CurrentScene;
    }
    
 

    List<float> uvs = new List<float>();
    List<uint> indices = new List<uint>();



    List<MeshData> _gpuMeshBuffers = new List<MeshData>();

    Rid _indexBufferId;
    Rid _uvBufferId;
    Rid _meshDataBufferId;

    void SetupBuffers() {
        SetupIndexAndUvBuffers();

        List<(RaytracerMeshes.MeshInstanceData, Rid)> blasMap = new List<(RaytracerMeshes.MeshInstanceData, Rid)>();
        foreach (var mesh in _meshInstanceList) {
            var blas = CreateBlas(mesh); 
            blasMap.Add( (mesh, blas));
        }
        _tlasId = CreateTlas(blasMap);
    }
    
    private void SetupIndexAndUvBuffers() {
        uvs.Clear();
        indices.Clear();
        _gpuMeshBuffers.Clear();
        
        
        foreach (var mesh in _meshInstanceList) {

            var indexBuff = mesh.Indices;
            var uvBuff = mesh.Uvs;

            int indexOffset = indices.Count;
            int uvOffset = uvs.Count;

            foreach (var i in  indexBuff) {
                indices.Add( (uint)i);
            }
            foreach (var uv in uvBuff) {
                uvs.Add( uv.X);
                uvs.Add( uv.Y);
            }
            
            MeshData mData = new MeshData()
            {
                indexBuffOffset = (uint)indexOffset, 
                uvOffset = (uint)uvOffset,
                metallic =  mesh.MaterialParams.Metallic,
                roughness = mesh.MaterialParams.Roughness,
                color = mesh.MaterialParams.Albedo,
                padding = 0
            };

            _gpuMeshBuffers.Add( mData);
        }

        ReadOnlySpan<byte> indexByteArr = MemoryMarshal.AsBytes(indices.ToArray().AsSpan());
        ReadOnlySpan<byte> uvByteArr = MemoryMarshal.AsBytes(uvs.ToArray().AsSpan());
        ReadOnlySpan< byte> meshDataByteArr = MemoryMarshal.AsBytes(_gpuMeshBuffers.ToArray().AsSpan());
        
        
        _indexBufferId = _rd.StorageBufferCreate( (uint)(sizeof(uint) * indices.Count), indexByteArr.ToArray() );
        _uvBufferId = _rd.StorageBufferCreate( (uint)(sizeof(float) * uvs.Count), uvByteArr.ToArray() );
        _meshDataBufferId = _rd.StorageBufferCreate( (uint)(32 * _gpuMeshBuffers.Count), meshDataByteArr.ToArray() );
        
    }
    
    Rid CreateBlas(RaytracerMeshes.MeshInstanceData mesh) {


        Vector3[] vertices = mesh.Vertices;
        int[] meshIndices = mesh.Indices;

        ReadOnlySpan<byte> vertexBytes = MemoryMarshal.AsBytes(vertices.AsSpan());
        ReadOnlySpan<byte> indexBytes = MemoryMarshal.AsBytes(meshIndices.AsSpan());

        Rid vertexBuffer = _rd.VertexBufferCreate((uint)vertexBytes.Length, vertexBytes, RenderingDevice.BufferCreationBits.AccelerationStructureBuildInputReadOnlyBit);
        Rid indexBuffer = _rd.IndexBufferCreate((uint)meshIndices.Length, RenderingDevice.IndexBufferFormat.Uint32, indexBytes,false);

        var accelGeometry = new RDAccelerationStructureGeometry()
        {
            VertexBuffer = vertexBuffer,
            VertexOffset = 0,
            VertexCount = (uint)vertices.Length,
            VertexStride = (uint)Marshal.SizeOf<Vector3>(),
            VertexFormat = RenderingDevice.DataFormat.R32G32B32Sfloat,

            IndexBuffer = indexBuffer,
            IndexOffset = 0,
            IndexCount = (uint)meshIndices.Length,
            Flags = RenderingDevice.AccelerationStructureGeometryFlagBits.OpaqueBit,

        };
        var blas = _rd.BlasCreate([accelGeometry], RenderingDevice.AccelerationStructureFlagBits.PreferFastTraceBit);

        var err = _rd.BlasBuild(blas);
        if (err != Error.Ok) {
            GD.PrintErr("Blas build error: ", err);
        }

        return blas;
    }

    
    Rid CreateTlas(IReadOnlyList<(RaytracerMeshes.MeshInstanceData,Rid)> blasTransforms) {
        GD.Print("Creating tlas with ", blasTransforms.Count, " instances");
        var rdInstances = new Array<RDAccelerationStructureInstance>();
        int id = 0; 
        
        
        
        foreach (var item in blasTransforms) {
            var (m, blas) = item;
            rdInstances.Add(new RDAccelerationStructureInstance()
            {
                Blas = blas,
                Transform = m.GlobalTransform,
                Id = (uint)id,
                Mask = 0xFF,
                Flags = RenderingDevice.AccelerationStructureInstanceFlagBits.TriangleFacingCullDisableBit,
                HitSbtRange = 1
            });
            id++;
        }

        var tlas = _rd.TlasCreate((uint)blasTransforms.Count,
            RenderingDevice.AccelerationStructureFlagBits.PreferFastTraceBit | RenderingDevice.AccelerationStructureFlagBits.AllowUpdateBit
        );

        var err = _rd.TlasBuild(tlas, rdInstances);
        if (err != Error.Ok) {
            GD.PrintErr("Tlas build error: ", err);
        }
        return tlas;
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
        
        RDUniform indexBuff = new RDUniform();
        indexBuff.SetUniformType( RenderingDevice.UniformType.StorageBuffer);
        indexBuff.Binding = 5;
        if(!_indexBufferId.IsValid) GD.Print( "Something is wrong with the index buffer");
        
        indexBuff.AddId( _indexBufferId);
        uniforms.Add(indexBuff);
        
        RDUniform uvBuff = new RDUniform();
        uvBuff.SetUniformType( RenderingDevice.UniformType.StorageBuffer);
        uvBuff.Binding = 6;
        uvBuff.AddId( _uvBufferId);
        uniforms.Add(uvBuff);
        
        RDUniform meshDataBuff = new RDUniform();
        meshDataBuff.SetUniformType( RenderingDevice.UniformType.StorageBuffer);
        meshDataBuff.Binding = 7;
        meshDataBuff.AddId( _meshDataBufferId);
        uniforms.Add(meshDataBuff);
        
        var samplerState = new RDSamplerState
        {
            MagFilter = RenderingDevice.SamplerFilter.Linear,
            MinFilter = RenderingDevice.SamplerFilter.Linear,
            RepeatU = RenderingDevice.SamplerRepeatMode.Repeat,
            RepeatV = RenderingDevice.SamplerRepeatMode.Repeat
        };


        Rid samplerRid = _rd.SamplerCreate(samplerState);
        
        RDUniform albedos = new RDUniform();
        RDUniform metallics = new RDUniform();
        RDUniform roughnesss = new RDUniform();
        
        albedos.SetUniformType( RenderingDevice.UniformType.SamplerWithTexture);
        metallics.SetUniformType( RenderingDevice.UniformType.SamplerWithTexture);
        roughnesss.SetUniformType( RenderingDevice.UniformType.SamplerWithTexture);
        
        albedos.Binding = 4;
        metallics.Binding = 8;
        roughnesss.Binding = 9;

        int count = 0;
        int maxCount = 100;
        foreach (var item in _meshInstanceList) {
            
            if( count++ > maxCount) break;

            var material = item.MaterialParams;
            
            albedos.AddId(samplerRid);
            albedos.AddId(material.AlbedoMap);
            
            metallics.AddId(samplerRid);
            metallics.AddId(material.MetallicMap);
            
            roughnesss.AddId(samplerRid);
            roughnesss.AddId(material.RoughnessMap);
            
        }

        while (count++ < maxCount) {
            albedos.AddId(samplerRid);
            albedos.AddId(GetFallbackTexture());
            metallics.AddId(samplerRid);
            metallics.AddId(GetFallbackTexture());
            roughnesss.AddId(samplerRid);
            roughnesss.AddId(GetFallbackTexture());
        }
        
        uniforms.Add(albedos);
        uniforms.Add(metallics);
        uniforms.Add(roughnesss);
        
   
        
        return uniforms;
    }
    
    private Rid _fallbackTexRid; 

    private Rid GetFallbackTexture()
    {
        if (_fallbackTexRid.IsValid) return _fallbackTexRid;

        var fmt = new RDTextureFormat {
            Width = 1, Height = 1,
            Format = RenderingDevice.DataFormat.R8G8B8A8Unorm,
            UsageBits = RenderingDevice.TextureUsageBits.SamplingBit
                        | RenderingDevice.TextureUsageBits.CanUpdateBit
        };
        var data = new byte[] { 255, 255, 255, 255 };
        _fallbackTexRid = _rd.TextureCreate(fmt, new RDTextureView(), new Godot.Collections.Array<byte[]> { data });
        return _fallbackTexRid;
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


    RaytracerMeshes.MeshInstanceData[] _meshInstanceList = null;
    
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

        if (RaytracerMeshes.Instance == null) {
            return;
        }
        if ( _meshInstanceList == null &&  !RaytracerMeshes.Instance.FetchAllMeshInstances(out _meshInstanceList)) {
            return;
        }

        if (!_initialized) {
            SetupBuffers();
            _initialized = true;
        }
        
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
        
        if (!_indexBufferId.IsValid || !_uvBufferId.IsValid || !_meshDataBufferId.IsValid) {
            SetupIndexAndUvBuffers();
        }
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

}

