using Elements.Core;
using FrooxEngine;

namespace BetterFbt.Mod;

/// <summary>
/// A ball with a label at every tracker, visible through the avatar. All of it is on local slots: nothing is sent, and
/// nobody else sees it.
/// </summary>
internal sealed class TrackerMarkers
{
    private readonly record struct Marker(Slot Slot, OverlayUnlitMaterial Ball, TextRenderer Label);

    private readonly Slot _root;
    private TextUnlitMaterial? _labelMaterial;
    private readonly List<Marker> _markers = new();

    /// <param name="space">The user root: tracker positions are in its space.</param>
    internal TrackerMarkers(Slot space) => _root = space.AddLocalSlot("Tracker markers");

    /// <param name="labels">One per tracker, null for a tracker without a marker.</param>
    internal void SetLabels(IReadOnlyList<MarkerLabel?> labels)
    {
        while (_markers.Count < labels.Count)
            _markers.Add(Create());
        for (var i = 0; i < _markers.Count; i++)
        {
            var (slot, ball, text) = _markers[i];
            var label = i < labels.Count ? labels[i] : null;
            slot.ActiveSelf = label != null;
            if (label is not { } shown)
                continue;
            var color = shown.Color switch
            {
                MarkerColor.Used => RadiantUI_Constants.Hero.GREEN,
                MarkerColor.Off => RadiantUI_Constants.Hero.RED,
                _ => RadiantUI_Constants.Neutrals.MIDLIGHT,
            };
            ball.FrontTintColor.Value = color;
            ball.BehindTintColor.Value = color;
            text.Color.Value = color;
            text.Text.Value = shown.Text;
        }
    }

    internal void Move(int index, float3 position, in Pose head)
    {
        var slot = _markers[index].Slot;
        if (!slot.ActiveSelf)
            return;
        slot.LocalPosition = position;
        // The user's own up, not the world's: the feet are seen from above.
        slot.LocalRotation = floatQ.LookRotation(position - head.Position.ToEngine(), head.Rotation.ToEngine() * float3.Up);
    }

    internal void Remove() => _root.Destroy();

    private Marker Create()
    {
        var slot = _root.AddLocalSlot("Tracker");
        var ball = slot.AttachMesh<SphereMesh, OverlayUnlitMaterial>();
        ball.mesh.Radius.Value = 0.025f;
        ball.material.RenderQueue.Value = 3500;
        var text = slot.AddLocalSlot("Label");
        text.LocalPosition = new float3(0f, 0.06f, 0f);
        var label = text.AttachComponent<TextRenderer>();
        label.Material.Target = _labelMaterial ??= CreateLabelMaterial();
        label.Size.Value = 0.5f;
        return new Marker(slot, ball.material, label);
    }

    private TextUnlitMaterial CreateLabelMaterial()
    {
        var material = _root.AttachComponent<TextUnlitMaterial>();
        material.ZTest.Value = ZTest.Always;
        material.RenderQueue.Value = 3501;
        material.OutlineColor.Value = colorX.Black;
        material.OutlineThickness.Value = 0.2f;
        material.FaceDilate.Value = 0.2f;
        return material;
    }
}
