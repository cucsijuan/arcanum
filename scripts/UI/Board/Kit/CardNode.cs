// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Client;
using Godot;

namespace Arcanum.UI.Board;

public enum CardHighlight { None, Playable, Selected, Attacking, Blocking }

/// <summary>
/// Visual for one card: its image when available, a text frame laid out like a printed card while it loads (or offline),
/// or Arcanum's card back when the card is hidden.
/// </summary>
public partial class CardNode : Control
{
    private static Shader? _roundedShader;
    private static Shader? _backShader;

    private readonly TextureRect _face = new();
    private readonly ColorRect _back = new();
    private readonly TextureRect _backImage = new(); // a card back design from the module, over the built-in one once downloaded
    private string? _requestedBack;
    private static Shader? _glowShader;
    private const float GlowPad = 12;
    private readonly ColorRect _glow = new();
    private readonly Panel _selectedOverlay = new();
    private readonly HBoxContainer _pips = new();

    // Number tags, one per corner so they never overlap: bottom-right the card's numbers in play,
    // with how far along it is beside them; top-left the size of a stack of identical tokens; top-right counters;
    // bottom-left status marks such as summoning sickness. All of them hide on the cards behind the top of a stack.
    private readonly Control _badgeLayer = new();
    private readonly PanelContainer _statBadge = new();
    private readonly Label _statLabelInPlay = BoardStyle.MakeLabel("", 13, Colors.White, bold: true);
    private readonly Label _statSecond = BoardStyle.MakeLabel("", 13, Colors.White, bold: true);
    private readonly PanelContainer _stackBadge = new();
    private readonly Label _stackLabel = BoardStyle.MakeLabel("", 14, Colors.White, bold: true);
    private readonly PanelContainer _marksBadge = new();
    private readonly Label _marksLabel = BoardStyle.MakeLabel("", 12, Colors.White, bold: true);
    private readonly PanelContainer _progressBadge = new();
    private readonly Label _progressLabel = BoardStyle.MakeLabel("", 13, Colors.White, bold: true);
    private readonly PanelContainer _counterBadge = new();
    private readonly Label _counterLabel = BoardStyle.MakeLabel("", 11, Colors.White);
    private readonly PanelContainer _caption = new();
    private readonly Label _captionLabel = BoardStyle.MakeLabel("", 12, Colors.White, bold: true);
    private readonly Panel _assigned = new();
    private readonly Label _assignedLabel = BoardStyle.MakeLabel("", 22, new Color("16171a"), bold: true);
    private string? _requestedImage;

    /// <summary>The card shown.</summary>
    public CardFace? Face { get; private set; }

    public int Id => Face?.Id ?? 0;

    public event Action<CardNode>? Clicked;
    public event Action<CardNode>? RightClicked;
    public event Action<CardNode>? HoverStarted;
    public event Action<CardNode>? HoverEnded;

    public bool IsHovered { get; private set; }

    /// <summary>Focused with a controller's arrows: pointed at, like a card under the mouse.</summary>
    public bool IsPadFocused { get; private set; }

    /// <summary>Under the mouse or focused with a controller's arrows (a card in the hand rises to the front).</summary>
    public bool IsPointedAt => IsHovered || IsPadFocused;

    /// <summary>Running move/rotate animation, killed when a new layout starts.</summary>
    public Tween? LayoutTween { get; set; }

    /// <summary>End state of the current layout animation (local to the parent).</summary>
    public Vector2 TargetPosition { get; set; }
    public Vector2 TargetSize { get; set; }

    /// <summary>Being dragged by the player; layout leaves it alone until released.</summary>
    public bool IsDragging { get; set; }

    public CardNode()
    {
        _roundedShader ??= GD.Load<Shader>("res://shaders/rounded_card.gdshader");
        _backShader ??= GD.Load<Shader>("res://shaders/card_back.gdshader");
        _glowShader ??= GD.Load<Shader>("res://shaders/glow_border.gdshader");

        MouseFilter = MouseFilterEnum.Stop;
        MouseDefaultCursorShape = CursorShape.PointingHand;

        BuildFrame();

        _face.MouseFilter = MouseFilterEnum.Ignore;
        _face.SetAnchorsPreset(LayoutPreset.FullRect);
        _face.ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize;
        _face.StretchMode = TextureRect.StretchModeEnum.Scale;
        _face.TextureFilter = TextureFilterEnum.LinearWithMipmaps;
        _face.Material = new ShaderMaterial { Shader = _roundedShader };
        AddChild(_face);

        _back.MouseFilter = MouseFilterEnum.Ignore;
        _back.SetAnchorsPreset(LayoutPreset.FullRect);
        _back.Material = new ShaderMaterial { Shader = _backShader };
        AddChild(_back);

        _backImage.MouseFilter = MouseFilterEnum.Ignore;
        _backImage.SetAnchorsPreset(LayoutPreset.FullRect);
        _backImage.ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize;
        _backImage.StretchMode = TextureRect.StretchModeEnum.Scale;
        _backImage.TextureFilter = TextureFilterEnum.LinearWithMipmaps;
        _backImage.Material = new ShaderMaterial { Shader = _roundedShader };
        _backImage.Visible = false;
        AddChild(_backImage);

        _selectedOverlay.MouseFilter = MouseFilterEnum.Ignore;
        _selectedOverlay.SetAnchorsPreset(LayoutPreset.FullRect);
        _selectedOverlay.Visible = false;
        AddChild(_selectedOverlay);

        _glow.MouseFilter = MouseFilterEnum.Ignore;
        _glow.SetAnchorsPreset(LayoutPreset.FullRect);
        _glow.OffsetLeft = -GlowPad; _glow.OffsetTop = -GlowPad; _glow.OffsetRight = GlowPad; _glow.OffsetBottom = GlowPad;
        _glow.Material = new ShaderMaterial { Shader = _glowShader };
        _glow.Visible = false;
        AddChild(_glow);

        _pips.MouseFilter = MouseFilterEnum.Ignore;
        _pips.AddThemeConstantOverride("separation", 1);
        _pips.Position = new Vector2(2, -15);
        AddChild(_pips);

        _badgeLayer.MouseFilter = MouseFilterEnum.Ignore;
        _badgeLayer.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(_badgeLayer);

        // The card's numbers in play, in the bottom-right corner.
        _statBadge.MouseFilter = MouseFilterEnum.Ignore;
        var statRow = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        statRow.AddThemeConstantOverride("separation", 0);
        statRow.AddChild(_statLabelInPlay);
        statRow.AddChild(_statSecond);
        _statBadge.AddChild(statRow);
        _statBadge.Visible = false;
        _badgeLayer.AddChild(_statBadge);
        // How far along it is, in the same corner (left of the numbers if it has both).
        _progressBadge.MouseFilter = MouseFilterEnum.Ignore;
        _progressBadge.AddThemeStyleboxOverride("panel", BoardStyle.Box(new Color("4a3a6b"), 6, new Color("0b0b0d"), 1));
        _progressBadge.AddChild(_progressLabel);
        _progressBadge.Visible = false;
        _badgeLayer.AddChild(_progressBadge);
        // Counters in the top-right corner, under the title.
        _counterBadge.MouseFilter = MouseFilterEnum.Ignore;
        _counterBadge.AddThemeStyleboxOverride("panel", BoardStyle.Box(new Color(0.1f, 0.1f, 0.12f, 0.9f), 8, BoardStyle.Playable, 1));
        _counterLabel.HorizontalAlignment = HorizontalAlignment.Right;
        _counterBadge.AddChild(_counterLabel);
        _counterBadge.Visible = false;
        _badgeLayer.AddChild(_counterBadge);
        // How many identical tokens this card stands for, top-left under the title.
        _stackBadge.MouseFilter = MouseFilterEnum.Ignore;
        _stackBadge.AddThemeStyleboxOverride("panel", BoardStyle.Box(new Color(0.06f, 0.06f, 0.08f, 0.94f), 9, Colors.White, 1));
        _stackBadge.AddChild(_stackLabel);
        _stackBadge.Visible = false;
        _badgeLayer.AddChild(_stackBadge);
        // Status marks, bottom-left.
        _marksBadge.MouseFilter = MouseFilterEnum.Ignore;
        _marksBadge.AddThemeStyleboxOverride("panel", BoardStyle.Box(new Color(0.1f, 0.1f, 0.12f, 0.9f), 6, new Color("8c8f99"), 1));
        _marksBadge.AddChild(_marksLabel);
        _marksBadge.Visible = false;
        _badgeLayer.AddChild(_marksBadge);

        // Short caption over the card, e.g. which player an attacker goes after.
        _caption.MouseFilter = MouseFilterEnum.Ignore;
        _caption.AddThemeStyleboxOverride("panel", BoardStyle.Box(new Color(0.05f, 0.05f, 0.06f, 0.9f), 6, BoardStyle.Attacking, 1));
        _caption.AddChild(_captionLabel);
        _caption.Visible = false;
        AddChild(_caption);

        // Big badge for damage being assigned to this card (damage assignment UI).
        _assigned.MouseFilter = MouseFilterEnum.Ignore;
        _assigned.Size = new Vector2(40, 40);
        _assigned.AddThemeStyleboxOverride("panel", BoardStyle.Box(new Color("ffb347"), 20, new Color("16171a"), 2));
        _assignedLabel.HorizontalAlignment = HorizontalAlignment.Center;
        _assignedLabel.VerticalAlignment = VerticalAlignment.Center;
        _assignedLabel.SetAnchorsPreset(LayoutPreset.FullRect);
        _assigned.AddChild(_assignedLabel);
        _assigned.Visible = false;
        AddChild(_assigned);

        MouseEntered += () => { IsHovered = true; ShineFoil(true); HoverStarted?.Invoke(this); };
        MouseExited += () => { IsHovered = false; ShineFoil(false); HoverEnded?.Invoke(this); };
        // Reached with a controller's arrows (a screen of cards to pick): focused is pointed at.
        FocusEntered += () =>
        {
            if (!PadFocus.UsingButtons) return;
            IsPadFocused = true;
            HoverStarted?.Invoke(this);
        };
        FocusExited += () =>
        {
            IsPadFocused = false;
            if (!IsHovered) HoverEnded?.Invoke(this);
        };
        Resized += ApplySize;
    }

    /// <summary>Mouse events made from touches carry this device id.</summary>
    private const int TouchDevice = -1;

    /// <summary>The card to pick the last touch showed (a touch screen has no pointer resting over a card).</summary>
    private static CardNode? _touchShown;

    /// <summary>The current touch landed on a card to pick (otherwise the one shown is put away).</summary>
    private static bool _touchOnCard;

    /// <summary>Where the card shown was and its name: the screen built again after a click puts a new one in its place.</summary>
    private static Rect2 _touchAt;
    private static string? _touchName;

    /// <summary>
    /// A touch on a card to pick (a collection, a deck being built): the first one shows it, as resting the pointer
    /// over it does; touching it again does what clicking it does (adds it, takes it out, picks it), and so does each
    /// touch after that while it stays shown. A card a click does nothing on is put away by the second touch.
    /// </summary>
    private void Touched()
    {
        _touchOnCard = true;
        bool sameInNewPlace = _touchShown is not null && (!IsInstanceValid(_touchShown) || !_touchShown.IsInsideTree())
            && _touchAt == GetGlobalRect() && _touchName == Face?.Name;
        if (sameInNewPlace)
        {
            _touchShown = this;
            HoverStarted?.Invoke(this);
        }
        if (_touchShown == this)
        {
            if (Clicked is not null)
            {
                _touchAt = GetGlobalRect();
                Clicked(this);
            }
            else
            {
                _touchShown = null;
                HoverEnded?.Invoke(this);
            }
            return;
        }
        PutTouchedAway();
        _touchShown = this;
        _touchAt = GetGlobalRect();
        _touchName = Face?.Name;
        HoverStarted?.Invoke(this);
    }

    /// <summary>How long a finger rests on a card before it does what a right click does (seconds).</summary>
    private const float LongPress = 0.6f;

    /// <summary>How far the finger may slide while held (further, it's scrolling a list).</summary>
    private const float HoldSlack = 14f;

    private bool _touchHeld, _heldLong;
    private int _holdSerial;
    private Vector2 _touchDownAt;

    /// <summary>
    /// A finger came down on a card to pick: it's a touch when lifted soon (see <see cref="Touched"/>); held still for
    /// <see cref="LongPress"/> it does what a right click does (takes a copy out, makes it the commander, sells it),
    /// showing the card too.
    /// </summary>
    private void TouchDown()
    {
        _touchOnCard = true;
        _touchHeld = true;
        _heldLong = false;
        _touchDownAt = GetGlobalMousePosition();
        int serial = ++_holdSerial;
        GetTree().CreateTimer(LongPress).Timeout += () =>
        {
            if (!IsInstanceValid(this) || serial != _holdSerial || !_touchHeld || RightClicked is null) return;
            if (!Input.IsMouseButtonPressed(MouseButton.Left) || GetGlobalMousePosition().DistanceTo(_touchDownAt) > HoldSlack) return;
            _heldLong = true;
            if (_touchShown != this)
            {
                PutTouchedAway();
                _touchShown = this;
                _touchAt = GetGlobalRect();
                _touchName = Face?.Name;
                HoverStarted?.Invoke(this);
            }
            RightClicked?.Invoke(this);
        };
    }

    /// <summary>A touch began somewhere (seen before the card under it, if any, gets it).</summary>
    public static void TouchBegan()
    {
        _touchOnCard = false;
        Callable.From(() => { if (!_touchOnCard) PutTouchedAway(); }).CallDeferred();
    }

    private static void PutTouchedAway()
    {
        if (_touchShown is { } shown && IsInstanceValid(shown)) shown.HoverEnded?.Invoke(shown);
        _touchShown = null;
    }

    public override void _GuiInput(InputEvent @event)
    {
        if (@event is InputEventMouseMotion motion && IsFoil && Size.X > 0 && Size.Y > 0)
            FoilAt = (motion.Position / Size).Clamp(Vector2.Zero, Vector2.One);
        if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Left, Device: TouchDevice } touch && PadFocus.IsPressable(this))
        {
            if (touch.Pressed) TouchDown();
            else if (_touchHeld && !_heldLong) Touched();
            if (!touch.Pressed) _touchHeld = false;
            AcceptEvent();
        }
        else if (@event is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
        {
            Clicked?.Invoke(this);
            AcceptEvent();
        }
        else if (@event is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Right })
        {
            RightClicked?.Invoke(this);
            AcceptEvent();
        }
        // Focused with a controller: the confirm button clicks it, the left face button right-clicks it.
        else if (HasFocus() && @event.IsActionPressed("ui_accept") && !@event.IsEcho())
        {
            Clicked?.Invoke(this);
            AcceptEvent();
        }
        else if (HasFocus() && @event is InputEventJoypadButton { Pressed: true, ButtonIndex: PadFocus.AltButton })
        {
            RightClicked?.Invoke(this);
            AcceptEvent();
        }
    }

    // ---------------------------------------------------------------- foil

    private float _foilShine;
    private Vector2 _foilAt = new(0.5f, 0.5f);
    private Tween? _foilTween;
    private CardNode? _foilSource;

    /// <summary>A foil copy shown face up: its picture shines under the pointer.</summary>
    public bool IsFoil => Face is { Foil: true };

    /// <summary>Where the pointer is on the card (0..1 across and down): the center of the foil shine.</summary>
    public Vector2 FoilAt
    {
        get => _foilAt;
        set { _foilAt = value; ((ShaderMaterial)_face.Material).SetShaderParameter("foil_at", value); }
    }

    /// <summary>The picture drawn in greys (a card the player doesn't have, in a collection).</summary>
    public bool Greyed
    {
        get => _greyed;
        set { _greyed = value; ((ShaderMaterial)_face.Material).SetShaderParameter("grey", value ? 1f : 0f); }
    }

    private bool _greyed;

    /// <summary>How much the foil shines (0–1): it fades in while the pointer is on the card.</summary>
    public float FoilShine
    {
        get => _foilShine;
        set { _foilShine = value; ((ShaderMaterial)_face.Material).SetShaderParameter("foil", IsFoil ? value * BoardStyle.FoilShine : 0f); }
    }

    /// <summary>Fades the foil shine in or out.</summary>
    public void ShineFoil(bool on)
    {
        if (_foilSource is not null) return;
        _foilTween?.Kill();
        if (!IsFoil) { FoilShine = 0; return; }
        _foilTween = CreateTween();
        _foilTween.TweenMethod(Callable.From<float>(v => FoilShine = v), FoilShine, on ? 1f : 0f, 0.25);
    }

    /// <summary>
    /// Shines like <paramref name="source"/> (the large preview of a hovered card follows the pointer on the small one);
    /// null to stop.
    /// </summary>
    public void MirrorFoil(CardNode? source)
    {
        _foilSource = source;
        _foilTween?.Kill();
        SetProcess(source is not null);
        if (source is null) FoilShine = 0;
    }

    // Only a mirroring preview needs to run every frame (overriding _Process turns processing on at ready).
    public override void _Ready() => SetProcess(_foilSource is not null);

    public override void _Process(double delta)
    {
        if (_foilSource is null) return;
        if (!IsInstanceValid(_foilSource)) { MirrorFoil(null); return; }
        FoilAt = _foilSource.FoilAt;
        FoilShine = _foilSource.FoilShine;
    }

    /// <summary>Use a Lanczos-resampled texture at this node's exact size (for the large hover preview).</summary>
    public bool SharpImage { get; set; }

    /// <summary>Shows the counters tag (off for the large preview, which lists counters beside the card).</summary>
    public bool ShowCounterBadge { get; set; } = true;

    /// <summary>
    /// A large menu preview: a double-faced card's other face is shown beside it, on the side with room (it hides with it).
    /// </summary>
    public bool ShowsOtherFace { get; set; }

    private CardNode? _otherFace;

    private void ShowOtherFace(CardFace face)
    {
        if (!ShowsOtherFace) return;
        if (face.OtherFace is not { } other)
        {
            if (_otherFace is not null) _otherFace.Visible = false;
            return;
        }
        if (_otherFace is null)
        {
            _otherFace = new CardNode { SharpImage = SharpImage, ShowCounterBadge = false, MouseFilter = MouseFilterEnum.Ignore };
            AddChild(_otherFace);
        }
        _otherFace.Size = Size;
        _otherFace.Setup(other, showCostPips: false);
        _otherFace.Visible = true;
        // Placed once the screen has positioned the preview this frame.
        Callable.From(() =>
        {
            if (_otherFace is null || !IsInstanceValid(_otherFace)) return;
            // Away from the pointer (the hovered card is on that side), where there is room.
            bool roomRight = GlobalPosition.X + 2 * Size.X + 12 < GetViewportRect().Size.X, roomLeft = GlobalPosition.X - Size.X - 12 >= 0;
            bool right = roomRight && (!roomLeft || GetGlobalMousePosition().X < GlobalPosition.X + Size.X / 2);
            _otherFace.Position = new Vector2(right ? Size.X + 12 : -Size.X - 12, 0);
        }).CallDeferred();
    }

    /// <summary>Special printings the picture's shader knows how to draw, numbered from 1 in this order.</summary>
    private static readonly string[] Finishes = new[] { "surge", "etched" }.Concat(Arcanum.Games.Cards.SpecialFoils.All).ToArray();

    public void Setup(CardFace face, bool showCostPips)
    {
        Face = face;
        ShowOtherFace(face);
        _face.FlipH = _face.FlipV = face.UpsideDown;

        bool showBack = !face.FaceUp;
        _back.Visible = showBack;
        FoilShine = _foilSource is not null ? FoilShine : IsHovered ? 1 : 0;
        ((ShaderMaterial)_face.Material).SetShaderParameter("finish", face.Finishes.Count == 0 ? 0 : Array.IndexOf(Finishes, face.Finishes.First()) + 1);
        if (showBack)
        {
            // Applied on every setup so the current card back setting is used even by nodes created earlier.
            var (backA, backB, accent) = BoardStyle.CardBackColors(BoardStyle.CardBack);
            var back = (ShaderMaterial)_back.Material;
            back.SetShaderParameter("color_a", backA);
            back.SetShaderParameter("color_b", backB);
            back.SetShaderParameter("accent", accent);
        }
        ShowBackImage(showBack ? BoardStyle.CardBackImageKey(BoardStyle.CardBack) : null);
        _face.Visible = false;
        _fallback.Visible = !showBack;
        _pips.Visible = showCostPips && !showBack;

        if (!showBack)
        {
            FillFrame(face, costShownAbove: showCostPips);
            BuildPips(face.Cost);
            var imageKey = face.ImageKey;
            if (imageKey is null)
            {
                _requestedImage = null;
                _face.Texture = null;
                _face.Visible = false; // e.g. a token without an exact picture: keep the text frame
            }
            else if (_requestedImage != imageKey)
            {
                _requestedImage = imageKey;
                _face.Texture = null; // never show the last card's picture for this one, while it loads or if it has none
                var name = face.Name;
                void Apply(Texture2D texture)
                {
                    if (!IsInstanceValid(this) || Face is null || Face.Name != name) return;
                    _face.Texture = texture;
                    _face.Visible = Face.FaceUp;
                    _fallback.Visible = !_face.Visible; // the picture replaces the text frame entirely
                }
                if (SharpImage)
                {
                    _face.TextureFilter = TextureFilterEnum.Linear;
                    CardImageCache.RequestSharp(imageKey, new Vector2I((int)Size.X, (int)Size.Y), Apply);
                }
                else
                {
                    CardImageCache.Request(imageKey, Apply);
                }
            }
            else if (_face.Texture is not null)
            {
                _face.Visible = true;
            }
            _fallback.Visible = !_face.Visible;
        }

        // The card's numbers in play, in the bottom-right corner (it rotates with the card).
        _statBadge.Visible = face.Stat is not null;
        _statLabelInPlay.Text = face.Stat?.Text ?? "";
        _statSecond.Text = face.Stat?.Second ?? "";
        if (face.Stat is { } stat)
        {
            _statBadge.AddThemeStyleboxOverride("panel", BoardStyle.Box(stat.Background, 6, stat.Border, stat.BorderWidth));
            var second = stat.SecondColor ?? Colors.White;
            _statSecond.AddThemeColorOverride("font_color", second);
            _statSecond.AddThemeColorOverride("font_outline_color", second);
        }
        _progressBadge.Visible = face.Progress is not null;
        _progressLabel.Text = face.Progress ?? "";

        // Counters, top-right: one line each (the large preview lists them beside the card instead).
        _counterBadge.Visible = face.Counters.Count > 0 && ShowCounterBadge;
        _counterLabel.Text = string.Join("\n", face.Counters);

        // Status marks, bottom-left.
        _marksBadge.Visible = face.Marks.Count > 0;
        _marksLabel.Text = string.Join(" ", face.Marks);
        ApplySize();
    }

    /// <summary>
    /// This card stands for a stack of <paramref name="count"/> identical tokens (the "\u00d7N" tag shows when more than one).
    /// A card behind the top of a stack shows no tags and ignores the mouse.
    /// </summary>
    public void SetStack(int count, bool behind)
    {
        _stackBadge.Visible = count > 1 && !behind;
        _stackLabel.Text = $"\u00d7{count}";
        _badgeLayer.Visible = !behind;
        MouseFilter = behind ? MouseFilterEnum.Ignore : MouseFilterEnum.Stop;
        ApplySize();
    }

    public void SetHighlight(CardHighlight highlight)
    {
        _glow.Visible = highlight != CardHighlight.None;
        // Only a *selected* card gets a tinted overlay; everything else is just a glowing border.
        _selectedOverlay.Visible = highlight == CardHighlight.Selected;
        if (highlight == CardHighlight.None) return;

        var color = highlight switch
        {
            CardHighlight.Playable => BoardStyle.Playable,
            CardHighlight.Attacking => BoardStyle.Attacking,
            CardHighlight.Blocking => BoardStyle.Blocking,
            _ => BoardStyle.Selected,
        };
        ((ShaderMaterial)_glow.Material).SetShaderParameter("glow_color", color);
        if (_selectedOverlay.Visible)
            _selectedOverlay.AddThemeStyleboxOverride("panel", BoardStyle.Box(color with { A = 0.28f }, (int)(Size.X * 0.055f)));
    }

    /// <summary>Shows (or hides with null) a short caption above the card.</summary>
    public void SetCaption(string? text)
    {
        _caption.Visible = text is not null;
        _captionLabel.Text = text ?? "";
        _caption.ResetSize();
        _caption.Position = new Vector2((Size.X - _caption.Size.X) / 2, -_caption.Size.Y - 4);
    }

    /// <summary>Shows (or hides with null) the damage currently assigned to this card.</summary>
    public void SetAssignedDamage(int? amount)
    {
        _assigned.Visible = amount is not null;
        _assignedLabel.Text = amount?.ToString() ?? "";
    }

    private void ApplySize()
    {
        const float Inset = 2;
        _statBadge.ResetSize();
        _statBadge.Position = new Vector2(Size.X - _statBadge.Size.X - Inset, Size.Y - _statBadge.Size.Y - Inset);
        _progressBadge.ResetSize();
        float progressRight = _statBadge.Visible ? _statBadge.Position.X - 2 : Size.X - Inset;
        _progressBadge.Position = new Vector2(progressRight - _progressBadge.Size.X, Size.Y - _progressBadge.Size.Y - Inset);
        // Top tags start below the title and type lines, so the card's name stays readable.
        float top = Mathf.Round(Size.Y * 0.28f);
        _stackBadge.ResetSize();
        _stackBadge.Position = new Vector2(Inset, top);
        _counterBadge.ResetSize();
        float counterTop = top;
        // On a narrow card the two tags would meet: counters go below the count.
        if (_stackBadge.Visible && _counterBadge.Visible && _stackBadge.Size.X + _counterBadge.Size.X + 3 * Inset > Size.X)
            counterTop += _stackBadge.Size.Y + 2;
        _counterBadge.Position = new Vector2(Size.X - _counterBadge.Size.X - Inset, counterTop);
        _marksBadge.ResetSize();
        _marksBadge.Position = new Vector2(Inset, Size.Y - _marksBadge.Size.Y - Inset);
        _assigned.Position = Size / 2 - _assigned.Size / 2;
        _assigned.PivotOffset = _assigned.Size / 2;
        _assigned.Rotation = -Rotation; // stays upright on tapped cards
        float radius = Size.X * 0.055f;
        ((ShaderMaterial)_face.Material).SetShaderParameter("rect_size", Size);
        ((ShaderMaterial)_face.Material).SetShaderParameter("radius", radius);
        ((ShaderMaterial)_back.Material).SetShaderParameter("rect_size", Size);
        ((ShaderMaterial)_back.Material).SetShaderParameter("radius", radius);
        ((ShaderMaterial)_backImage.Material).SetShaderParameter("rect_size", Size);
        ((ShaderMaterial)_backImage.Material).SetShaderParameter("radius", radius);
        var glow = (ShaderMaterial)_glow.Material;
        glow.SetShaderParameter("rect_size", Size + new Vector2(GlowPad * 2, GlowPad * 2));
        glow.SetShaderParameter("pad", GlowPad);
        glow.SetShaderParameter("radius", radius);
        PivotOffset = Size / 2;
    }

    /// <summary>
    /// Shows the picture of the module's card back design <paramref name="key"/> over the built-in back once it has
    /// been downloaded; null hides it (a face-up card, or a built-in design).
    /// </summary>
    /// <summary>
    /// The card faces the player across the table: its back is seen upside down (the built-in back is the same both
    /// ways up; a module's back picture is turned).
    /// </summary>
    public bool BackUpsideDown
    {
        get => _backImage.FlipV;
        set => _backImage.FlipH = _backImage.FlipV = value;
    }

    private void ShowBackImage(string? key)
    {
        _requestedBack = key;
        if (key is null)
        {
            _backImage.Visible = false;
            return;
        }
        _backImage.Visible = _backImage.Texture is not null && _backImage.Texture.ResourceName == key;
        CardImageCache.Request(key, texture =>
        {
            if (!IsInstanceValid(this) || _requestedBack != key) return;
            texture.ResourceName = key;
            _backImage.Texture = texture;
            _backImage.Visible = true;
        });
    }

    private void BuildPips(IReadOnlyList<CostPip> cost)
    {
        foreach (var child in _pips.GetChildren()) child.QueueFree();
        foreach (var pip in cost) _pips.AddChild(BoardStyle.MakePip(pip));
    }
}
