extends Node3D


# Called when the node enters the scene tree for the first time.
func _ready() -> void:
	pass 

func SetupBlasAndTlas():
	var meshRenderers: Array[Node] = find_children("*","GeometryInstance3D",true,false)

	var rd : RenderingDevice = RenderingServer.get_rendering_device()
	var acclerationGeometry : Array[RDAccelerationStructureGeometry];
	
	for i in meshRenderers:
		var geometryInstance : GeometryInstance3D = i as GeometryInstance3D
		var geometry = RDAccelerationStructureGeometry.new();
		
		


	pass

func _process(delta: float) -> void:
	pass
