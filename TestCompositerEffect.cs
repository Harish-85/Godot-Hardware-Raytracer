using Godot;

namespace Raytracer;

[Tool]
[GlobalClass]
public partial class TestCompositerEffect : CompositorEffect {

    [Export(PropertyHint.File)] RDShaderFile computeShader;
    
    public TestCompositerEffect() {
        EffectCallbackType = EffectCallbackTypeEnum.PostTransparent;
    }
    
    public override void _RenderCallback(int effectCallbackType, RenderData renderData) {
        if (effectCallbackType == (int)EffectCallbackType) {
            
        }
    }
}


class ComputeShader {
    public ComputeShader(string shaderCode) {
        
    }
}