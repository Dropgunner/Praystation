#nullable enable
using System.Collections.Generic;
using System.Numerics;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.GameObjects;
using Robust.Shared.Graphics;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests.Praystation;

/// <summary>Record draw order and pixel positions from the real map overlay in a headless client.</summary>
internal sealed class MapDrawingHandle() : DrawingHandleScreen(Texture.White)
{
    public readonly List<(Vector2 Position, float Radius, Color Color)> Circles = new();
    public readonly List<UIBox2> Labels = new();
    public int CirclesBeforeLastLabel { get; private set; }

    public override void DrawCircle(Vector2 position, float radius, Color color, bool filled = true)
        => Circles.Add((position, radius, color));

    public override void DrawRect(UIBox2 rect, Color color, bool filled = true)
    {
        Labels.Add(rect);
        CirclesBeforeLastLabel = Circles.Count;
    }

    public override void SetTransform(in Matrix3x2 mat) { }
    public override Matrix3x2 GetTransform() => Matrix3x2.Identity;
    public override void UseShader(ShaderInstance? shader) { }
    public override ShaderInstance? GetShader() => null;
    public override void DrawLine(Vector2 from, Vector2 to, Color color) { }
    public override void DrawPrimitives(DrawPrimitiveTopology topology, Texture texture,
        ReadOnlySpan<DrawVertexUV2DColor> vertices) { }
    public override void DrawPrimitives(DrawPrimitiveTopology topology, Texture texture,
        ReadOnlySpan<ushort> indices, ReadOnlySpan<DrawVertexUV2DColor> vertices) { }
    public override void RenderInRenderTarget(IRenderTarget target, Action action, Color? clearColor) { }
    public override void DrawTextureRectRegion(Texture texture, UIBox2 rect, UIBox2? region = null,
        Color? modulate = null) { }
    public override void DrawEntity(EntityUid entity, Vector2 position, Vector2 scale, Angle? worldRot,
        Angle eyeRotation = default, Direction? overrideDirection = null, SpriteComponent? sprite = null,
        TransformComponent? xform = null, SharedTransformSystem? xformSystem = null,
        IReadOnlyList<SpriteComponent.PostShaderEntry>? postShaders = null) { }
}
