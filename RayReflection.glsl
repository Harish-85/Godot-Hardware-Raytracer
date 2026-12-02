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
    float metallic;
    float roughness;
    vec3 albedo;
    float padding;
};
layout(set = 0, binding = 7, std430) buffer meshDataBuff { 
    MeshData meshData[];
};


layout( set = 0, binding = 4) uniform sampler2D albedoTextures[100];
layout( set = 0, binding = 8) uniform sampler2D metallicTextures[100];
layout( set = 0, binding = 9) uniform sampler2D roughnessTextures[100];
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

vec3 FresnelSchlick( vec3 n, vec3 ray,float metallic,float roughness,vec3 albedo){
    vec3 f0 = vec3 (0.04);
    f0 = mix(f0, albedo, vec3(metallic));
    float cosTheta = dot( n, -ray);
    cosTheta = min(cosTheta,1.0);
    vec3 f = f0 + (max(vec3(1.0 - roughness),f0)- f0) *  pow(clamp(1.0 - cosTheta, 0.0, 1.0), 5.0);
    return f;
}

vec2 getHitUV(MeshData mData, uint triIndex, vec2 barycentrics) {
    uint baseIdx = mData.indexBuffOffset + triIndex * 3u;
    uint i0 = indices[baseIdx];
    uint i1 = indices[baseIdx + 1u];
    uint i2 = indices[baseIdx + 2u];

    uint uOff0 = mData.uvOffset + i0 * 2u;
    uint uOff1 = mData.uvOffset + i1 * 2u;
    uint uOff2 = mData.uvOffset + i2 * 2u;

    vec2 uv0 = vec2(uvs[uOff0], uvs[uOff0 + 1u]);
    vec2 uv1 = vec2(uvs[uOff1], uvs[uOff1 + 1u]);
    vec2 uv2 = vec2(uvs[uOff2], uvs[uOff2 + 1u]);

    float w0 = 1.0 - barycentrics.x - barycentrics.y;
    return uv0 * w0 + uv1 * barycentrics.x + uv2 * barycentrics.y;
}

//this is some bullshit , this should be a pass but i am lazy
float GetMetallicOfPixel(vec3 targetWsPos, vec3 cam){
    vec3 toSurface = targetWsPos - cam;
    float dist = length(toSurface);
    vec3 primaryDir = toSurface / dist;
    
    float tMin = max(0.001, dist - 0.05);
    float tMax = dist + 0.05;

    rayQueryEXT rq;
    rayQueryInitializeEXT(
            rq,
            tlas,
            gl_RayFlagsOpaqueEXT,
            0xFF,
            cam,
            tMin,
            primaryDir,
            tMax
    );
    while (rayQueryProceedEXT(rq)) {}

    float f0 = 0.04;
    const bool committed_intersection = true;
    if (rayQueryGetIntersectionTypeEXT(rq, true) != gl_RayQueryCommittedIntersectionNoneEXT) {
        uint intersection_custom_instance_id = rayQueryGetIntersectionInstanceCustomIndexEXT(rq, committed_intersection);
        vec2 intersection_barycentrics = rayQueryGetIntersectionBarycentricsEXT(rq, committed_intersection);
        bool intersection_front_face = rayQueryGetIntersectionFrontFaceEXT(rq, committed_intersection);
        //  vec3 intersection_hit_distance = length(rayQueryGetIntersectionTEXT(rq, committed_intersection) * ray_direction);
        uint triIndex = rayQueryGetIntersectionPrimitiveIndexEXT(rq,committed_intersection);
        MeshData meshData = meshData[intersection_custom_instance_id];
        vec2 uv = getHitUV( meshData,triIndex,intersection_barycentrics);

        f0 = textureLod(metallicTextures[nonuniformEXT(intersection_custom_instance_id)],uv,0.0).b * meshData.metallic;
        
    }
    
    return f0;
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
    
    if(normalRoughness.w > .6) return;
    
    vec3 normal = normalize(mat3(params.camToWorld) * viewNormal);
    //vec3 reflectDir = reflect(forward,normal);
    vec3 reflectDir = reflect(forward,normal);

    
    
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
        vec2 uv = getHitUV( meshData,triIndex,intersection_barycentrics);
        
        
        vec4 albedo = textureLod(albedoTextures[nonuniformEXT(intersection_custom_instance_id)],uv,0.0) * vec4(meshData.albedo.xyz,1.0);
        
        
        
        float roughness = textureLod(roughnessTextures[nonuniformEXT(intersection_custom_instance_id)],uv,0.0).g;
        //float metallic = textureLod(metallicTextures[nonuniformEXT(intersection_custom_instance_id)],uv,0.0).b;
        
        
        vec4 screenColor = imageLoad( color,screenUV );
        float metallic = GetMetallicOfPixel( worldPos,camPos);
        vec3 fresnel = FresnelSchlick(normal,forward,metallic,roughness,screenColor.xyz);
        
        vec3 finalColor = mix( screenColor.xyz, albedo.xyz,fresnel);
        
        imageStore(color,screenUV,vec4(finalColor,0.0));
        imageStore(color, screenUV, vec4(albedo.xyz, 1.0));
        //imageStore(color,screenUV,albedo);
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