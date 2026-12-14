# Animal draw path study (HopelessBiosphere, 2026-11-03)

Goal: draw about 1,000 animated animals with the game's own lighting, shadows and fog, at low CPU cost.
Animation: vertex-animation texture (VAT), 30 frames, read by vertex id, two frames blended.
Per animal: position, heading, phase, scale.

Sources read (read only): /home/claude/hm/il/VRage.Render11.il, VRage.Render.il, VRage.Game.il, Sandbox.Game.il.
VRage.dll was disassembled with monodis into the scratchpad to read `VRage.MyInstanceData`.
Shaders: /mnt/user-data/uploads/Content/Shaders/.
Prior art: biosphere/Game/FishShader.cs, water/src/GpuWater.cs.

## 1. The instance-buffer path

### API (VRage.Render.il, class VRageRender.MyRenderProxy)
- `CreateRenderInstanceBuffer(string, MyRenderInstanceBufferType, ...)` sends `MyRenderMessageCreateRenderInstanceBuffer` (ID, ParentID, DebugName, Type).
- `MyRenderInstanceBufferType`: Cube = 0, Generic = 1, Invalid = 2.
- `UpdateRenderInstanceBufferRange(uint id, MyInstanceData[] instanceData, int offset = 0, bool trimEnd = false)` (line 23506) sends one `MyRenderMessageUpdateRenderInstanceBufferRange` (ID, InstanceData, StartOffset, Trim).
- `SetInstanceBuffer(uint entityId, uint instanceBufferId, int instanceStart, int instanceCount, BoundingBox entityLocalAabb, MyInstanceData[] instanceData = null)` (line 23989) sends `MyRenderMessageSetInstanceBuffer`.

### Game user (Sandbox.Game.il, line ~339860)
- `Sandbox.Game.WorldEnvironment.MyInstancedRenderSector/InstancedModelBuffer` (environment items).
- It makes one render entity per sector and model: `CreateRenderEntity(..., flags 0x4818, ...)`.
- 0x4818 = CastShadows (0x8) | Visible (0x10) | ForceOldPipeline (0x800) | DistanceFade (0x4000) (enum `VRageRender.RenderFlags`, VRage.Render.il line 21061).
- It makes one Generic instance buffer, then calls `UpdateRenderInstanceBufferRange(id, Instances, 0, false)`, then `SetInstanceBuffer(renderObjectId, bufferId, 0, LastOccupiedInstanceSlot, aabb)`.

### Per-instance data
- `VRage.MyInstanceData` (VRage.dll): `HalfVector4 m_row0, m_row1, m_row2, ColorMaskHSV`. Total 32 bytes.
- The constructor `MyInstanceData(Matrix)` packs row0 = (M11, M21, M31, M41), row1 = (M12, M22, M32, M42), row2 = (M13, M23, M33, M43).
- The translation is in the W of each row. It is half precision (fp16).
- The constructor does not set ColorMaskHSV. ColorMaskHSV is a public field. We can write it.
- GPU layout: `VRageRender.Vertex.MyVertexFormatGenericInstance` = HalfVector4 row0, row1, row2, colorMaskHSV (VRage.Render11.il line 120337).
- `MyInstancing.Create` sets Stride = sizeof(MyVertexFormatGenericInstance) for Generic.
- `MyInstancing.RebuildGeneric` copies each MyInstanceData with `SharpDX.Utilities.CopyMemory(..., Stride)`. So the two layouts are the same.
- Shader input: `VRageRender.MyGenericInstanceComponent.AddComponent` adds TEXCOORD `float4 matrix_row0..2` and `float4 colormask`, format 10 (R16G16B16A16_FLOAT). Its code is `__instance_matrix = construct_matrix_43(input.matrix_row0, input.matrix_row1, input.matrix_row2);` and `__colormask = input.colormask;`.

### Update path and cost
- Game thread: one message per buffer per update (`MyMessagePool.Get` + `EnqueueMessage`). No copy on the game thread. The message holds a reference to our array.
- Render thread: `MyRender11.ProcessMessageInternal` (line ~87936) calls `MyInstancing.UpdateGeneric(id, msg.InstanceData, msg.InstanceData.Length)`.
- **StartOffset and Trim are not read by the render side.** No IL in VRage.Render11 loads them. Every update replaces the whole buffer.
- `UpdateGeneric`: if the length changed, it allocates new `Vector3[]` Positions and `bool[]` VisibilityMask (GC). If the length is the same, it allocates nothing.
- `RebuildGeneric`: one 32-byte CopyMemory per visible instance into a byte array, then `UpdateVertexBuffer`.
- `UpdateVertexBuffer`: resize the vertex buffer if needed, then `MyMapping.MapDiscard(MyImmediateRC.RC, VB)` + `WriteAndPosition` + `Unmap`. One map per update.
- For 1,000 instances: 32 KB per frame. This was not measured.
- The render thread keeps the array (`MyInstancingInfo.InstanceData`). Do not change an array after you send it. Use a ring of arrays (3 or more) of the same length.
- Moving instances every frame is possible: send one Range message per buffer per frame.

### Max instances
- Not found. No limit in `MyInstancing`. The CPU array starts at 0x400 bytes and grows by 1.5 (`MyArrayHelpers.InitOrReserve`). The vertex buffer is resized to fit.

## 2. Shader side

### How an instanced vertex gets its data
- Variant flag: `MyRenderableComponent.RebuildLodProxy` adds 0x4000 (`MyShaderUnifiedFlags.USE_GENERIC_INSTANCING`) when the instancing Type is Generic.
- The input layout is `MyInstancingInfo.Layout` (mesh streams + the instance stream).
- In `__prepare_interface` (Geometry/VertexTemplateBase.hlsli), `TRANSFER_VERTEX_COMPONENTS` runs first. It fills `__instance_matrix` and `__colormask`.
- `__colormask` is declared `float4 __colormask = 1;`. It is always initialised. The X4000 error seen for simple instancing (`__instance_keyColor`) cannot happen here.
- The wind branch (the FishShader anchor) runs after the instance transform. `__colormask` is in scope there. So the per-instance ColorMaskHSV (4 halves) is available to our branch.
- `windScale` and `windFrequency` come from `object_.windScaleAndFreq` for every path that is not merge-instancing and not voxel. So the negative-WindScale flag also works for a generic-instanced model. The object constants are per render entity (per buffer).
- Change needed in FishShader.Branch: under `USE_GENERIC_INSTANCING`, read `__colormask` (per instance), not `object_.key_color` (per buffer).
- `position_instance` in the wind branch is already in the instance's space times `__instance_matrix` (line "position_instance = mul(positionScaled, __instance_matrix)"). A VAT offset must be added to `position_object` before that line, or transformed by `(float3x3)__instance_matrix`. The anchor is after the transform. So the VAT branch needs a second anchor or must rotate its offset.
- The final `result.key_color = __colormask.xyz` goes to the pixel shader. Our materials have add-map alpha 0. So the key colour does not tint them (as for the fish).

### SV_VertexID
- `Geometry/Passes/GBuffer/VertexStage.hlsli` and `Depth/VertexStage.hlsli` declare `uint sv_vertex_id : SV_VertexID` and call `__prepare_interface(input, sv_vertex_id)`. The id is in scope in `__prepare_interface`.
- `sv_instance_id` is not passed (default 0). We do not need it.
- The old pipeline draws with `MyRenderContext.DrawIndexedInstanced(IndexCount, InstanceCount, StartIndex, BaseVertex, StartInstance)` (MyDepthPass.RecordCommandsInternal, IL_0139; MyGBufferPass the same).
- The id is the index-buffer value. Whether BaseVertex is added is a Direct3D rule. The game files do not show it. Measure it with a probe (colour by vertex id).
- The id is the vertex index in the .mwm vertex buffer. Build the VAT from the .mwm vertex order, not from the FBX.
- Each model LOD has its own vertices. Give each LOD its own material WindScale code (VAT row) or use one LOD.

### Free texture slot
- `MyRenderingPass.Begin` (base of MyGBufferPass, MyDepthPass, MyForwardPass; each override calls the base first) binds VS t10, t11, t12 (`MyBigMeshTable`), PS t10.., t28, t29, and cbuffers 0, 1, 5, 6.
- Merge-instancing groups bind VS t13, t14 (`MyMaterialMergeGroup.BuildProxy`, BindFlag 1).
- Material SRVs are PS only (`MyMeshMaterialInfo.CreateProxy`, BindFlag 2).
- No VS slot above 14 is bound by these passes. Use VS t40 (GpuWater already uses t40-t44 in a different pass, so pick t45 or check).
- Bind it in a postfix on `MyRenderingPass.Begin`, on that pass's own RC. Passes can record on deferred contexts. A bind on the immediate context does not reach them.

## 3. Passes, culling, LOD
- Instanced proxies are drawn by `MyGBufferPass`, `MyDepthPass` (shadow cascades) and `MyForwardPass` (environment probe) with `DrawIndexedInstanced` when `MyRenderableProxy.InstanceCount != 0`.
- `MyRenderingPass.FilterRenderable` drops them only when `MyRenderSettings.DrawInstancedMeshes` is false.
- Shadows: from the render entity flag CastShadows (0x8).
- Do not set DistanceFade (0x4000). It makes the `DISTANCE_FADE` code shrink the model with distance.
- Culling: per render entity, by its AABB. The AABB is `LocalAabb` from SetInstanceBuffer. `MyInstancingInfo.SetVisibility` exists but nothing calls it. No per-instance culling.
- Keep the AABB larger than the herd range. Or update it with `UpdateRenderObject(id, worldMatrix?, localAabb?)` (VRage.Render.il line 23733).
- LOD: per render entity. `MyRenderableComponent.UpdateAfterCull` -> `CalculateViewerDistanceSquared` (actor distance) -> `UpdateLodState`. For a generic buffer `SetInstancing` sets `m_lodDistanceMultiplierInv = 1`. All instances in a buffer use the same LOD.
- SetInstanceBuffer converts the actor to the old pipeline (`MyComponentConverter.ConvertActorToTheOldPipeline`).

## 4. One entity per animal (the fish path)
- A move goes `MyPositionComponent.OnWorldPositionChanged` -> `MyEntity.UpdateGamePruningStructure` -> children -> physics `OnWorldPositionChanged` -> `RaiseOnPositionChanged` -> `MyRenderComponentBase.InvalidateRenderObjects`.
- `InvalidateRenderObjects` sends one `MyRenderMessageUpdateRenderObject` (MatrixD, LastMomentUpdateIndex) per render object.
- 1,000 animals = 1,000 messages per frame, 1,000 pruning moves, 1,000 actor moves in the render cull tree.
- Draw calls: one per entity per mesh part per pass. The G-buffer and each shadow cascade count. A buffer gives one per pass.
- The render-side handler of UpdateRenderObject was not traced further.

## Recommendation
1. Use Generic instance buffers on render-only entities (no MyEntity per animal).
2. Use one buffer per species per cell of about 64 m. Put the render entity matrix at the cell centre. Reason: fp16 translation. 32-64 m gives a step of 0.016-0.03 m. 512 m gives 0.25 m.
3. Flags: CastShadows | Visible | ForceOldPipeline. No DistanceFade.
4. Each frame, per cell: fill a new MyInstanceData[] from the ring. Rows = heading and scale. ColorMaskHSV = (phase offset, rate, species/LOD code, spare). Send UpdateRenderInstanceBufferRange.
5. In the shader, phase = frac(frameTime * rate + colormask.x). Phase needs no per-frame CPU write.
6. Bind the VAT in a postfix on MyRenderingPass.Begin, VS slot 45, raw, and clear it after.
7. Add the VAT offset to position_object before the instance transform. This needs a second anchor in VertexTemplateBase.hlsli.

## Risks
- SV_VertexID may or may not include BaseVertex. Probe it.
- The .mwm importer may reorder or split vertices. Build the VAT from the .mwm.
- One LOD per buffer. A cell near the camera draws all its animals at LOD0.
- Culling is per cell only. Animals behind the camera in a visible cell are drawn.
- Every update re-uploads the whole buffer (StartOffset is ignored).
- Do not reuse an array before the render thread has used it.
- The new GeometryStage2 pipeline is not used. If Keen removes the old pipeline, this path stops.
- Normals: the VAT must also store normals, or the light does not follow the pose.
