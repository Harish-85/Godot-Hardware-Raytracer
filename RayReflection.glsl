#[compute]
#version 460
#extension GL_EXT_samplerless_texture_functions : require
#extension GL_EXT_ray_query : require
#extension GL_EXT_nonuniform_qualifier : require

layout(local_size_x = 1, local_size_y = 1, local_size_z = 1) in;

layout(set = 0, binding = 2) uniform texture2D depthTex;
layout(set = 0, binding = 1) uniform texture2D normRoughTex;
layout(rgba16f, set = 0, binding = 0) uniform image2D color;
layout(set = 0, binding = 3) uniform accelerationStructureEXT tlas;

layout(set=0 , binding = 5, std430) buffer indicesList { uint indices[];};
layout(set=0 , binding = 6, std430) buffer uvList { float uvs[];};

struct MeshData {
    uint indexBuffOffset;
    uint uvOffset;
    uint pad0;
    uint pad1;
};
layout(set = 0, binding = 7, std430) buffer meshDataBuff { 
    MeshData meshData[];
};


layout( set = 0, binding = 4) uniform sampler2D albedoTextures[10];
//layout( set = 0, binding = 5) uniform sampler2D roughTextures[];
//layout( set = 0, binding = 6) uniform sampler2D normalTextures[];

layout(push_constant,std430) uniform Params{
    mat4 invViewProjMat;
    mat4 camToWorld;

} params;

vec4 normal_roughness_compatibility(vec4 p_normal_roughness) {
    float roughness = p_normal_roughness.w;
    if (roughness > 0.5) {
        roughness = 1.0 - roughness;
    }
    roughness /= (127.0 / 255.0);
    return vec4(normalize(p_normal_roughness.xyz * 2.0 - 1.0) * 0.5 + 0.5, roughness);
}
void main() {
    ivec2 screenUV = ivec2(gl_GlobalInvocationID.xy);

    ivec2 size = imageSize(color);

    vec2 uv = (vec2(screenUV) + 0.5) / vec2(size.xy);

    vec2 adjustedUv = (uv - 0.5) * 2.0;

    vec4 normRough = texelFetch(normRoughTex, screenUV, 0);
    float rawDepth = texelFetch(depthTex, screenUV, 0).r;
    vec4 worldPosH = params.invViewProjMat * vec4(adjustedUv, rawDepth, 1.0);
    vec3 worldPos = worldPosH.xyz / worldPosH.w;

    vec3 camPos = params.camToWorld[3].xyz;
    vec3 forward = normalize(worldPos-camPos);
    vec4 normalRoughness = normal_roughness_compatibility(normRough);
    vec3 viewNormal = normalize(normalRoughness.xyz * 2.0 - 1.0);
    vec3 normal = normalize(mat3(params.camToWorld) * viewNormal);
    //vec3 reflectDir = reflect(forward,normal);
    vec3 reflectDir = reflect(forward,normal);

    uint dbg = indices[0]; // forces the binding to exist
    
    
    rayQueryEXT rq;
    vec3 rayOrigin = worldPos;
    rayQueryInitializeEXT(rq,tlas,gl_RayFlagsOpaqueEXT,0xFF, rayOrigin,0.001,reflectDir,1000.0);
    
    //rayQueryProceedEXT(rq);
    while (rayQueryProceedEXT(rq)) {}


    const bool committed_intersection = true;
    if(rayQueryGetIntersectionTypeEXT(rq,true) != gl_RayQueryCommittedIntersectionNoneEXT){
        //reflect ray hit
        uint intersection_custom_instance_id = rayQueryGetIntersectionInstanceCustomIndexEXT(rq, committed_intersection);
        vec2 intersection_barycentrics = rayQueryGetIntersectionBarycentricsEXT(rq, committed_intersection);
        bool intersection_front_face = rayQueryGetIntersectionFrontFaceEXT(rq, committed_intersection);
      //  vec3 intersection_hit_distance = length(rayQueryGetIntersectionTEXT(rq, committed_intersection) * ray_direction);
        uint triIndex = rayQueryGetIntersectionPrimitiveIndexEXT(rq,committed_intersection);
        
        
        MeshData meshData = meshData[intersection_custom_instance_id];
        uint i0 = indices[meshData.indexBuffOffset + triIndex * 3 ];
        uint i1 = indices[meshData.indexBuffOffset + triIndex * 3 + 1];
        uint i2 = indices[meshData.indexBuffOffset + triIndex * 3 + 2];

        uint uOff0 = meshData.uvOffset + i0 * 2;
        vec2 uv0 = vec2(uvs[uOff0], uvs[uOff0 + 1]);
        
        uint uOff1 = meshData.uvOffset + i1 * 2;
        vec2 uv1 = vec2(uvs[uOff1], uvs[uOff1 + 1]);

        uint uOff2 = meshData.uvOffset + i2 * 2;
        vec2 uv2 = vec2(uvs[uOff2], uvs[uOff2 + 1]);
        

        float w0 = 1.0 - intersection_barycentrics.x - intersection_barycentrics.y;
        vec2 uv = uv0 * w0 + uv1 * intersection_barycentrics.x + uv2 * intersection_barycentrics.y;
        
        
        vec4 albedo = textureLod(albedoTextures[nonuniformEXT(intersection_custom_instance_id)],uv,0.0);
        
        imageStore(color,screenUV,albedo);
        //imageStore(color,screenUV,vec4(uv.xy,0,1));
        //imageStore(color,screenUV,vec4(intersection_barycentrics.xy,0,1));
        //imageStore(color,screenUV,vec4(1,1,1,1) * triIndex / 1000.0);
        
    }else{
        //imageStore(color,screenUV,color);
        
    }
  //  imageStore(color, screenUV, vec4(fract(params.camToWorld[3].xyz), 1.0));
    //imageStore(color, screenUV, vec4(normal,0));
    //imageStore(color, screenUV, vec4(fract(worldPos) * 0.5, 1.0));
    //imageStore(color, screenUV, vec4(vec3(pow(d.r, 0.1)), 1.0));
}