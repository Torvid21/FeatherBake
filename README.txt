This tool bakes NormalizedCrow's feather and fur shader to a normal unity mesh. This improves GPU-side preformance by 2-5x, and makes it work (ish) in fallback.

Baking:
	1. Import the package
	2. In the top panel, Go to Tools->Torvid->FeathersAndFur Bake Mesh.
	3. In the window, assign in your avatar's Skinned Mesh Renderer from the Scene.
	4. Click "Bake Cards" (generates a copy of the mesh and a new material with the shader swapped)
	5. click "Assign Baked" (swaps out the mesh and material for the baked ones)

FBX Export:
	1. In the top panel, Go to Tools->Torvid->Export FBX
	2. Install the required unity package if you don't already have it.
	3. In the window, assign in your avatar's Root Object from the Scene.
	4. Click Export!

Not all features of the original shader work in the baked version, but important ones like clothing masks, color, etc should.

If you encounter bugs with the tool, or something not working right after bake, feel free to poke @Torvid on telegram ^^. I can't guarantee 100% availability, but making the tool less buggy would be nice.

Check https://torvid.net/featherbake/ for the latest version.
