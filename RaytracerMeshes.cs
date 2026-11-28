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
	// Called when the node enters the scene tree for the first time.
	[Export] private WorldEnvironment _camera;
	
	public override void _Ready() {
		RaytracerCompositerEffect rtEffect = FindEffect(_camera);
		rtEffect.SetSceneGeometry( SceneTreeHelper.FindAllRaytracedMeshes());
	}
	public RaytracerCompositerEffect FindEffect(WorldEnvironment camera)
	{
		Compositor compositor = camera?.Compositor;
		if (compositor?.CompositorEffects == null)
			return null;

		foreach (CompositorEffect effect in compositor.CompositorEffects)
		{
			if (effect is RaytracerCompositerEffect rtEffect)
				return rtEffect;
		}
		
		
		return null;
	}

}
