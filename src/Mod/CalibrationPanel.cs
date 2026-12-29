using Elements.Core;
using FrooxEngine;
using FrooxEngine.UIX;

namespace BetterFbt.Mod;

/// <summary>
/// The small panel in front of the user while calibrating and shortly after. On a local slot: nothing is sent, and
/// nobody else sees it.
/// </summary>
internal sealed class CalibrationPanel
{
    // The scale and row height of the game's own windows. One space everywhere: around
    // the content and between all parts of it.
    private const float Scale = 0.0005f, Width = 800f, Space = 24f, Title = 48f, Status = 40f, Row = 64f,
        TextSize = 32f, MessageSeconds = 8f;

    private static CalibrationPanel? _open;

    private readonly Slot _root;
    private readonly Text _status;
    private readonly Button _cancel, _again, _scale, _lock;
    private readonly List<Button> _buttons = new();
    private readonly Slot _scaleRow, _lockRow;
    private readonly Canvas _canvas;
    private readonly LazyFollow _follow = new(distance: 1f, drop: 0.2f);
    private float? _closeIn;

    internal static CalibrationPanel Open(World world)
    {
        if (_open is { IsClosed: false } open && open._root.World == world)
            return open;
        CloseOpen();
        return _open = new CalibrationPanel(world);
    }

    private CalibrationPanel(World world)
    {
        // Below the user root, so that it moves along and goes away with it.
        _root = world.LocalUser.Root.Slot.AddLocalSlot("Full body calibration");
        try
        {
            _root.LocalScale = float3.One * Scale;
            _canvas = _root.AttachComponent<Canvas>();
            var ui = CreateWindow(_canvas, "Better FBT", () =>
            {
                if (CalibrationSession.Active != null)
                    CalibrationSession.Toggle(world);
                else
                    CloseOpen();
            });
            ui.VerticalLayout(Space);
            ui.Style.TextAutoSizeMax = TextSize;
            ui.Style.Height = Status;
            _status = ui.Text((LocaleString)"", bestFit: true, Alignment.MiddleLeft);
            ui.Style.Height = Row;
            _scale = AddChoice(ui, "Avatar scale", () => Change(world, o => o.Scale = AvatarOverrides.Next(o.Scale)), out _scaleRow);
            _lock = AddChoice(ui, "Lock mode", () => Change(world, o => o.Lock = AvatarOverrides.Next(o.Lock)), out _lockRow);
            _cancel = AddColored(ui, "Cancel", RadiantUI_Constants.Hero.RED, world);
            _again = AddColored(ui, "Again", RadiantUI_Constants.Hero.CYAN, world);
            Resize(calibrating: true);
        }
        catch
        {
            _root.Destroy();
            throw;
        }
    }

    internal bool IsClosed => _root.IsRemoved;

    /// <summary>A laser or finger is on a button.</summary>
    internal bool IsPointedAt => _buttons.Any(b => b.IsHovering.Value);

    /// <summary>
    /// The same window as RadiantUI_Panel.SetupPanel, which cannot be used here: its shared sprites and materials are
    /// synced components, and a laser cannot grab a local slot.
    /// </summary>
    private UIBuilder CreateWindow(Canvas canvas, string title, Action close)
    {
        var root = canvas.Slot;
        var ui = new UIBuilder(canvas);
        var style = ui.Style;
        style.TextColor = RadiantUI_Constants.TEXT_COLOR;
        style.HighlightColor = RadiantUI_Constants.LABEL_COLOR;
        style.ButtonColor = RadiantUI_Constants.BUTTON_COLOR;
        style.ButtonSpriteColor = colorX.White;
        style.ButtonTextPadding = 2f;
        style.DisabledColor = RadiantUI_Constants.BUTTON_DISABLED_COLOR;
        style.DisabledAlpha = 0.25f;
        style.NineSliceSizing = NineSliceSizing.FixedSize;
        style.ButtonSprite = RoundSprite(root, OfficialAssets.Graphics.UI.Circle.Circle_, Row); // fully round ends

        var background = ui.Panel(RadiantUI_Constants.BG_COLOR,
            RoundSprite(root, OfficialAssets.Graphics.UI.Circle.Light_Border.Circle_Phi2, 80.33f), style.NineSliceSizing);
        var material = root.AttachComponent<UI_UnlitMaterial>();
        material.ZWrite.Value = ZWrite.On;
        material.Sidedness.Value = Sidedness.Double;
        material.OffsetFactor.Value = 10f;
        material.OffsetUnits.Value = 4000f;
        background.Material.Target = material;

        ui.HorizontalHeader(Space + Title, out var header, out var content);
        ui.NestInto(header);
        ui.HorizontalLayout(Space, Space, Space, 0f, Space);
        ui.PushStyle();
        ui.Style.FlexibleWidth = 1f;
        ui.Text((LocaleString)title, bestFit: true, Alignment.MiddleLeft);
        ui.Style.FlexibleWidth = -1f;
        ui.Style.MinWidth = Title;
        ui.Style.ButtonIconPadding = 8f;
        // No fixed corner size: this one is a full circle.
        ui.Style.ButtonSprite = root.AttachSprite(OfficialAssets.Common.Particles.Disc, uncompressed: true);
        OnPress(ui.Button(OfficialAssets.Graphics.Icons.Inspector.Close,
            new colorX?(RadiantUI_Constants.Hero.RED), RadiantUI_Constants.Sub.RED), close);
        ui.PopStyle();
        ui.NestOutFrom(header);
        ui.NestInto(content);
        content.AddFixedPadding(Space);
        return ui;
    }

    private static SpriteProvider RoundSprite(Slot root, Uri texture, float size)
    {
        var sprite = root.AttachSprite(texture);
        sprite.Borders.Value = float4.One * 0.5f;
        sprite.FixedSize.Value = size;
        return sprite;
    }

    /// <summary>A label on the left and a button with the current choice on the right. A press goes to the next choice.</summary>
    private Button AddChoice(UIBuilder ui, string label, Action pressed, out Slot row)
    {
        var button = ui.HorizontalElementWithLabel((LocaleString)label, 0.4f, () => AddButton(ui, pressed),
            gap: Space / (Width - 2f * Space));
        row = button.Slot.Parent.Parent;
        return button;
    }

    private Button AddButton(UIBuilder ui, Action pressed) => OnPress(ui.Button((LocaleString)"..."), pressed);

    /// <summary>A normal button with coloured text.</summary>
    private Button AddColored(UIBuilder ui, string text, in colorX textColor, World world)
    {
        ui.PushStyle();
        ui.Style.TextColor = textColor;
        var button = OnPress(ui.Button((LocaleString)text), () => CalibrationSession.Toggle(world));
        ui.PopStyle();
        return button;
    }

    private Button OnPress(Button button, Action pressed)
    {
        _buttons.Add(button);
        button.LocalPressed += (_, _) => Guard.Run("Calibration button", () =>
        {
            CalibrationSession.Active?.IgnoreHeldTriggers();
            pressed();
        });
        return button;
    }

    /// <summary>The window is as high as what it shows.</summary>
    private void Resize(bool calibrating)
    {
        _scaleRow.ActiveSelf = _lockRow.ActiveSelf = _cancel.Slot.ActiveSelf = calibrating;
        _again.Slot.ActiveSelf = !calibrating;
        var rows = calibrating ? 3 : 1;
        var height = Space + Title + Space + Status + rows * (Space + Row) + Space;
        var size = new float2(Width, height);
        if (_canvas.Size.Value != size)
            _canvas.Size.Value = size;
    }

    private static void Change(World world, Action<AvatarOverride> change)
    {
        if (WornAvatar.Current(world) is not { } worn)
            return;
        var value = Storage.Overrides.Find(worn.Key) ?? new AvatarOverride();
        change(value);
        Storage.Overrides.Set(worn.Key, value);
        Storage.SaveOverrides();
        worn.RecheckSoon();
    }

    /// <summary>Stays open until it is closed.</summary>
    internal void Show(string status, colorX? color = null)
    {
        _closeIn = null;
        Set(_status, status);
        var shown = color ?? RadiantUI_Constants.TEXT_COLOR;
        if (_status.Color.Value != shown)
            _status.Color.Value = shown;
    }

    /// <summary>Goes away by itself after a few seconds.</summary>
    internal void ShowMessage(string message, colorX? color = null)
    {
        Show(message, color);
        _closeIn = MessageSeconds;
    }

    /// <summary>Every frame, from the local user's root.</summary>
    internal static void UpdateOpen(World world)
    {
        if (_open is not { } panel)
            return;
        if (panel.IsClosed)
            _open = null;
        else if (panel._root.World == world)
            panel.Update(world);
    }

    private void Update(World world)
    {
        var delta = world.Time.Delta;
        if (world.Focus == World.WorldFocus.Background || (_closeIn -= delta) <= 0f)
        {
            CloseOpen();
            return;
        }
        var root = world.LocalUser.Root;
        var pose = _follow.Update(new Pose(root.LocalHeadPosition.ToNumerics(),
            Quaternion.Normalize(root.LocalHeadRotation.ToNumerics())), delta);
        (_root.LocalPosition, _root.LocalRotation) = (pose.Position.ToEngine(), pose.Rotation.ToEngine());

        var calibrating = CalibrationSession.Active != null;
        Resize(calibrating);
        if (!calibrating)
            return;
        var choice = WornAvatar.Current(world) is { } worn ? Storage.Overrides.Find(worn.Key) : null;
        Set(_scale.Label, CalibrationText.Choice(choice?.Scale));
        Set(_lock.Label, CalibrationText.Choice(choice?.Lock));
    }

    private static void Set(Text text, string value)
    {
        if (text.Content.Value != value)
            text.Content.Value = value;
    }

    internal static void CloseOpen()
    {
        if (_open is not { } panel)
            return;
        _open = null;
        if (!panel.IsClosed)
            panel._root.World.RunSynchronously(() => panel._root.Destroy()); // it may be in another world
    }
}
