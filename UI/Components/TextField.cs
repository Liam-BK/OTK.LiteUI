using System.Runtime.InteropServices;
using System.Text;
using OpenTK.Mathematics;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Common.Input;
using OpenTK.Windowing.GraphicsLibraryFramework;
using OTK.LiteUI.UI.Interfaces;
using OTK.LiteUI.Core;
using OTK.LiteUI.UI.Rendering;
using OTK.LiteUI.UI.Utilities;

/// <summary>
/// Specifies whether a text field accepts single-line or multiline text.
/// </summary>
public enum TextFieldMode
{
    /// <summary>
    /// Restricts text input to a single line.
    /// </summary>
    SingleLine,
    /// <summary>
    /// Allows text input across multiple lines.
    /// </summary>
    MultiLine
}

namespace OTK.LiteUI.UI.Components
{
    /// <summary>
    /// An editable text field supporting text input, caret movement, text selection,
    /// and scrolling. Supports both single-line and multiline editing.
    /// </summary>
    public class TextField : NineSlice, IScrollable
    {
        protected readonly Label label;

        public static float ScrollMultiplier = 5.0f;

        /// <summary>
        /// Gets or sets the anchor used by the text field and its text label.
        /// </summary>
        [UIProperty]
        public override AnchorType Anchor
        {
            get => base.Anchor; set
            {
                base.Anchor = value;
                label.Anchor = value;
            }
        }

        /// <summary>
        /// Gets or sets the text displayed and edited by the text field.
        /// Raises <see cref="OnTextChanged"/> when the text changes.
        /// </summary>
        [UIProperty]
        public string Text
        {
            get => label.Text ?? "";
            set
            {
                if (label is not null)
                {
                    bool textChanged = value != label.Text;
                    label.Text = value;
                    caretLine = Math.Clamp(caretLine, 0, label.TotalLines - 1);
                    selectionAnchorLine = caretLine;
                    if (textChanged) OnTextChanged?.Invoke();
                }
            }
        }

        /// <summary>
        /// Gets the bounds of the text label.
        /// </summary>
        public Vector4 TextBounds
        {
            get
            {
                return label.Bounds;
            }
        }

        /// <summary>
        /// Gets the clipping bounds applied to the text label.
        /// Returns <see cref="Vector4.Zero"/> when no clipping bounds are assigned.
        /// </summary>
        public Vector4 LabelClipBounds
        {
            get
            {
                return label.ClipBounds ?? Vector4.Zero;
            }
        }

        private UIQuad caret = new();

        protected bool LockMode = false;

        private TextFieldMode _mode = TextFieldMode.MultiLine;

        /// <summary>
        /// Gets or sets the editing mode of the text field.
        /// </summary>
        /// <remarks>
        /// The mode cannot be changed when <c>LockMode</c> is enabled by a derived component.
        /// </remarks>
        [UIProperty]
        public TextFieldMode Mode
        {
            get
            {
                return _mode;
            }
            set
            {
                if (!LockMode) _mode = value;
            }
        }

        /// <summary>
        /// Gets the dimensions of the caret.
        /// </summary>
        public Vector2 CaretSize
        {
            get
            {
                return caret.size;
            }
        }

        /// <summary>
        /// Gets or sets the colour of the caret.
        /// </summary>
        [UIProperty]
        public Vector4 CaretColour
        {
            get
            {
                return caret.colour;
            }
            set
            {
                caret.colour = value;
            }
        }

        private int GlobalCaretIndex
        {
            get
            {
                if (label is null) return 0;
                return label.FindInsertionOffset(caretLine) + caretIndex;
            }
        }

        private int GlobalAnchorIndex
        {
            get
            {
                if (label is null) return 0;
                return label.FindInsertionOffset(selectionAnchorLine) + selectionAnchorIndex;
            }
        }

        private int SubstringStartIndex
        {
            get => GlobalCaretIndex <= GlobalAnchorIndex ? GlobalCaretIndex : GlobalAnchorIndex;
        }

        /// <summary>
        /// Gets the visible text viewport, excluding the field's inset.
        /// </summary>
        public Vector4 ViewPort
        {
            get
            {
                return new Vector4(Bounds.X + Inset, Bounds.Y + Inset, Bounds.Z - Inset, Bounds.W - Inset);
            }
        }

        /// <summary>
        /// Gets or sets the bounds of the text field.
        /// Updating the bounds also updates the text clipping area, text sizing,
        /// and caret dimensions and position.
        /// </summary>
        [UIProperty]
        public override Vector4 Bounds
        {
            get => base.Bounds;
            set
            {
                base.Bounds = value;
                if (label is not null)
                {
                    label.ClipBounds = ViewPort;
                    AutoScaleTextSize();
                    caret.size = new Vector2(Canvas.InvDPIScaleX, TextSize + Label.LineSpacing);
                    UpdateLabelOrigin();
                }
            }
        }

        private Vector2 LabelPosition
        {
            get
            {
                return new Vector2(Bounds.X + Inset - ScrollOffset.X, Bounds.W - TextSize - Label.LineSpacing * 0.5f - Inset + ScrollOffset.Y);
            }
        }

        private const float defaultTextSize = 25.0f;

        public int TotalLines => label.TotalLines;

        /// <summary>
        /// Gets or sets the size of the displayed text.
        /// </summary>
        [UIProperty]
        public float TextSize
        {
            get
            {
                return label is not null ? label.Size : 0;
            }
            set
            {
                if (label is not null)
                {
                    label.Size = value;
                    UpdateLabelOrigin();
                }
            }
        }

        /// <summary>
        /// Sets the font style of the underlying Label.
        /// </summary>
        public string FontKey
        {
            set
            {
                if (label is not null) label.FontKey = value;
            }
        }

        /// <summary>
        /// Gets whether the text field can receive keyboard focus.
        /// </summary>
        public override bool CanFocus => true;

        /// <summary>
        /// Gets the maximum horizontal and vertical scroll offsets.
        /// </summary>
        public Vector2 MaxScroll
        {
            get
            {
                if (label is null) return Vector2.Zero;
                var view = ViewPort;
                return new Vector2(Math.Max(label.Width - (view.Z - view.X), 0), Math.Max(label.Height - (view.W - view.Y) - Inset + Label.LineSpacing, 0));
            }
        }

        private Vector2 _scrollOffset = Vector2.Zero;


        /// <summary>
        /// Gets or sets the current horizontal and vertical scroll offsets.
        /// The offsets are clamped to the available scroll range.
        /// Vertical scrolling is disabled in single-line mode.
        /// </summary>
        public Vector2 ScrollOffset
        {
            get
            {
                return _scrollOffset;
            }
            set
            {
                _scrollOffset = new Vector2(Math.Clamp(value.X, 0, MaxScroll.X), Mode == TextFieldMode.SingleLine ? 0 : Math.Clamp(value.Y, 0, MaxScroll.Y));
            }
        }

        private const float caretBlinkTime = 0.5f;

        private bool _caretVisible = false;

        /// <summary>
        /// Gets whether the caret is currently visible within the text field's viewport.
        /// </summary>
        public bool CaretVisible
        {
            get
            {
                float halfWidth = caret.size.X * 0.5f;
                float halfHeight = caret.size.Y * 0.5f;
                var view = ViewPort;
                return IsVisible && _caretVisible && IsFocused && !(caret.position.X - halfWidth > view.Z || caret.position.X + halfWidth < view.X || caret.position.Y - halfHeight > view.W || caret.position.Y + halfHeight < view.Y);
            }
        }

        private float _caretBlinkAccumulation = 0;

        private int _caretIndex = 0;

        /// <summary>
        /// Gets or sets the caret's horizontal character index within the current line.
        /// </summary>
        public int caretIndex
        {
            get { return _caretIndex; }
            set { _caretIndex = Math.Clamp(value, 0, Text.Length); }
        }

        private int _caretLine = 0;

        /// <summary>
        /// Gets or sets the zero-based index of the line containing the caret.
        /// </summary>
        public int caretLine
        {
            get { return _caretLine; }
            set { _caretLine = Math.Clamp(value, 0, TotalLines - 1); }
        }

        /// <summary>
        /// Gets the preferred horizontal caret position used when navigating between lines.
        /// </summary>
        public float desiredX = 0;

        private int _selectionAnchorIndex = 0;
        public int selectionAnchorIndex
        {
            get { return _selectionAnchorIndex; }
            set { _selectionAnchorIndex = Math.Clamp(value, 0, Text.Length); }
        }

        private int _selectionAchorLine = 0;
        protected int selectionAnchorLine
        {
            get { return _selectionAchorLine; }
            set { _selectionAchorLine = Math.Clamp(value, 0, TotalLines - 1); }
        }

        private bool IsSelecting
        {
            get => GlobalAnchorIndex != GlobalCaretIndex;
        }

        private bool IsClicked = false;

        private int SelectedRange
        {
            get => Math.Abs(GlobalAnchorIndex - GlobalCaretIndex);
        }

        /// <summary>
        /// Gets the text label's origin position.
        /// </summary>
        public Vector2 GetTextPos { get => label.Origin; }

        /// <summary>
        /// Gets or sets whether the text field and its label are visible.
        /// </summary>
        [UIProperty]
        public override bool IsVisible
        {
            get => base.IsVisible;
            set
            {
                base.IsVisible = value;
                label.IsVisible = base.IsVisible;
            }
        }

        /// <summary>
        /// Occurs when Enter is pressed while editing the text field.
        /// </summary>
        public event Action? OnEnterPressed;

        /// <summary>
        /// Occurs when the text field's text changes.
        /// </summary>
        public event Action? OnTextChanged;

        /// <summary>
        /// Gets or sets whether the text size automatically adjusts to the field's bounds.
        /// </summary>
        [UIProperty]
        public bool AutoScaleTextByBounds { get; set; } = false;

        /// <summary>
        /// Initializes a text field on the specified canvas.
        /// </summary>
        /// <param name="canvas">The canvas to register the text field with.</param>
        /// <param name="bounds">The bounds of the text field.</param>
        /// <param name="inset">The inset between the text and the field's edges.</param>
        /// <param name="uvInset">The texture coordinate inset of the background.</param>
        /// <param name="colour">The background colour of the text field.</param>
        public TextField(UICanvas canvas, Vector4 bounds, float inset = 10, float uvInset = 0.25F, Vector4? colour = null) : base(canvas, bounds, inset, uvInset, colour)
        {
            this.Canvas = canvas;
            var textColour = new Vector4(0, 0, 0, 1);
            label = new Label(canvas, LabelPosition, TextSize)
            {
                Colour = textColour,
                ClipBounds = ViewPort
            };
            float viewPortHeight = (ViewPort.W + Bounds.W) * 0.5f - (ViewPort.Y + Bounds.Y) * 0.5f;
            TextSize = Math.Min(Math.Max(1, viewPortHeight * 0.5f), defaultTextSize);
            caret.size = new Vector2(canvas.InvDPIScaleX, TextSize + Label.LineSpacing);
            caret.colour = textColour;
            caret.textureLayer = -1;
            UpdateCaretPosition();
            canvas.Deregister(label);
            if (GetType() == typeof(TextField)) Identifier = Canvas.GetNextIdentifier(typeof(TextField));
        }

        /// <summary>
        /// Initializes a text field on the default canvas.
        /// </summary>
        /// <param name="bounds">The bounds of the text field.</param>
        /// <param name="inset">The inset between the text and the field's edges.</param>
        /// <param name="uvInset">The texture coordinate inset of the background.</param>
        /// <param name="colour">The background colour of the text field.</param>
        /// <exception cref="InvalidOperationException">
        /// Thrown when no default canvas is assigned.
        /// </exception>
        public TextField(Vector4 bounds, float inset = 10, float uvInset = 0.25F, Vector4? colour = null) : this(UICanvas.Default ?? throw new InvalidOperationException("Default Canvas must not be null for this Constructor. Try Creating a new UICanvas or assigning a UICanvas instance to UICanvas.Default"), bounds, inset, uvInset, colour) { }

        private void ResetCaret()
        {
            caretLine = 0;
            caretIndex = 0;

            selectionAnchorLine = 0;
            selectionAnchorIndex = 0;
        }

        private void UpdateLabelOrigin()
        {
            label.Origin = LabelPosition;
            label.ForceUpdateGlyphs();
            UpdateCaretPosition();
        }

        private void AutoScaleTextSize(bool force = false)
        {
            if (!AutoScaleTextByBounds && !force) return;
            var textSizeMultiplier = 0.85f;
            label.Size = Math.Max(Math.Min((ViewPort.W - ViewPort.Y) * textSizeMultiplier, defaultTextSize), 5);
        }

        private void ApplyAutoScroll()
        {
            var view = ViewPort;

            float halfWidth = caret.size.X * 0.5f;
            float halfHeight = caret.size.Y * 0.5f;

            float left = caret.position.X - halfWidth;
            float right = caret.position.X + halfWidth;
            float bottom = caret.position.Y - halfHeight;
            float top = caret.position.Y + halfHeight;

            Vector2 scroll = ScrollOffset;

            if (right > view.Z) scroll.X += right - view.Z;

            else if (left < view.X) scroll.X -= view.X - left;

            if (top > view.W)
            {
                float diff = top - view.W;
                scroll.Y -= diff;
            }
            else if (bottom < view.Y)
            {
                float diff = view.Y - bottom;
                scroll.Y += diff;
            }

            ScrollOffset = scroll;

            UpdateLabelOrigin();
        }

        private void RemoveCharacter(int range = 1)
        {
            if (GlobalCaretIndex >= Text.Length) return;
            var sb = new StringBuilder(Text);
            sb.Remove(SubstringStartIndex, range);
            Text = sb.ToString();
            label.ForceUpdateGlyphs();
        }

        private void UpdateCaretPosition()
        {
            caret.position = label.FindCaretPosFromIndex(caretIndex, caretLine);
        }

        private void UpdateBlinkTime(float deltaTime)
        {
            _caretBlinkAccumulation += deltaTime;
            if (_caretBlinkAccumulation >= caretBlinkTime)
            {
                _caretBlinkAccumulation -= caretBlinkTime;
                _caretVisible = !_caretVisible;
            }
        }

        private void SetCaretVisible()
        {
            _caretVisible = true;
            _caretBlinkAccumulation = 0;
        }

        private void MoveLeft()
        {
            if (caretIndex <= 0 && caretLine > 0)
            {
                caretLine = Math.Max(0, caretLine - 1);
                caretIndex = label.FindLineEndIndex(caretLine);
            }
            else
            {
                caretIndex = Math.Max(0, caretIndex - 1);
            }
            var visualOffset = Canvas.AnchorTypeOffsets[(int)Anchor](Canvas.CanvasSize, this).X;
            desiredX = label.FindCaretPosFromIndex(caretIndex, caretLine).X + visualOffset;
        }

        private void MoveUp()
        {
            if (caretLine == 0)
            {
                caretIndex = 0;
            }
            else
            {
                var visualOffset = Canvas.AnchorTypeOffsets[(int)Anchor](Canvas.CanvasSize, this).X;
                var x = label.FindCaretPosFromIndex(caretIndex, caretLine).X + visualOffset;
                caretLine = Math.Max(0, caretLine - 1);
                // caretIndex = label.FindCaretIndexFromPos(x, caretLine);
                caretIndex = Math.Min(label.FindLineEndIndex(caretLine), label.FindCaretIndexFromPos(desiredX, caretLine));
            }
        }

        private void MoveRight()
        {
            if (caretLine < label.TotalLines - 1 && caretIndex >= label.FindLineEndIndex(caretLine))
            {
                caretIndex = 0;
                caretLine++;
            }
            else if (caretIndex < label.FindLineEndIndex(caretLine))
            {
                caretIndex++;
            }
            var visualOffset = Canvas.AnchorTypeOffsets[(int)Anchor](Canvas.CanvasSize, this).X;
            desiredX = label.FindCaretPosFromIndex(caretIndex, caretLine).X + visualOffset;
        }

        private void MoveDown()
        {
            if (caretLine >= label.TotalLines - 1)
            {
                caretIndex = label.FindLineEndIndex(caretLine);
            }
            else
            {
                var visualOffset = Canvas.AnchorTypeOffsets[(int)Anchor](Canvas.CanvasSize, this).X;
                var x = label.FindCaretPosFromIndex(caretIndex, caretLine).X + visualOffset;
                caretLine = Math.Min(label.TotalLines - 1, caretLine + 1);
                // caretIndex = label.FindCaretIndexFromPos(x, caretLine);
                // caretIndex = Math.Min(label.FindLineEndIndex(caretLine), desiredColumn);
                caretIndex = Math.Min(label.FindLineEndIndex(caretLine), label.FindCaretIndexFromPos(desiredX, caretLine));
            }
        }

        private void CollapseSelectionLeft()
        {
            var globalIndex = GlobalCaretIndex;
            var globalAnchor = GlobalAnchorIndex;
            if (!IsSelecting) return;
            if (globalAnchor > globalIndex)
            {
                selectionAnchorIndex = caretIndex;
                selectionAnchorLine = caretLine;
            }
            else if (globalIndex > globalAnchor)
            {
                caretIndex = selectionAnchorIndex;
                caretLine = selectionAnchorLine;
            }
        }

        private void CollapseSelectionRight()
        {
            var globalIndex = GlobalCaretIndex;
            var globalAnchor = GlobalAnchorIndex;
            if (!IsSelecting) return;
            if (globalAnchor > globalIndex)
            {
                caretIndex = selectionAnchorIndex;
                caretLine = selectionAnchorLine;
            }
            else if (globalIndex > globalAnchor)
            {
                selectionAnchorIndex = caretIndex;
                selectionAnchorLine = caretLine;
            }
        }

        private void HandleTextEditShortcuts(KeyboardKeyEventArgs e)
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows) || RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            {
                if (e.Control && e.Key == Keys.C) Copy();
                else if (e.Control && e.Key == Keys.X) Cut();
                else if (e.Control && e.Key == Keys.V) Paste();
            }
            else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            {
                if (e.Command && e.Key == Keys.C) Copy();
                else if (e.Command && e.Key == Keys.X) Cut();
                else if (e.Command && e.Key == Keys.V) Paste();
            }
            else if (RuntimeInformation.IsOSPlatform(OSPlatform.FreeBSD))
            {
                if (e.Shift && e.Control && e.Key == Keys.C) Copy();
                else if (e.Shift && e.Control && e.Key == Keys.X) Cut();
                else if (e.Shift && e.Control && e.Key == Keys.V) Paste();
            }
        }

        private void Copy()
        {
            Canvas.ClipboardString = Text.Substring(SubstringStartIndex, Math.Max(0, SelectedRange));
        }

        private void Cut()
        {
            Copy();
            var range = SelectedRange;
            CollapseSelectionLeft();
            RemoveCharacter(range);
        }

        private void Paste()
        {
            var inserted = Canvas.ClipboardString;
            var range = SelectedRange;

            CollapseSelectionLeft();
            RemoveCharacter(range);

            var sb = new StringBuilder(Text);
            sb.Insert(GlobalCaretIndex, inserted);
            Text = sb.ToString();

            int lastNewLine = inserted.LastIndexOf('\n');

            if (lastNewLine >= 0)
            {
                int newLines = inserted.Count(c => c == '\n');
                caretLine += newLines;
                caretIndex = inserted.Length - lastNewLine - 1;
            }
            else
            {
                caretIndex += inserted.Length;
            }

            label.ForceUpdateGlyphs();
            CollapseSelectionRight();
        }

        private void SubmitHighlightData(Renderer renderer)
        {
            try
            {
                var globalIndex = GlobalCaretIndex;
                var globalAnchor = GlobalAnchorIndex;
                if (globalIndex == globalAnchor) return;
                var visualOffset = Canvas.AnchorTypeOffsets[(int)Anchor](Canvas.CanvasSize, this);
                if (caretLine == selectionAnchorLine)
                {
                    var left = label.FindCaretPosFromIndex(globalIndex < globalAnchor ? caretIndex : selectionAnchorIndex, globalIndex < globalAnchor ? caretLine : selectionAnchorLine);
                    var right = label.FindCaretPosFromIndex(globalIndex < globalAnchor ? selectionAnchorIndex : caretIndex, globalIndex < globalAnchor ? selectionAnchorLine : caretLine);
                    var highlightQuad = new UIQuad
                    {
                        position = new Vector2((left.X + right.X) * 0.5f, (left.Y + right.Y) * 0.5f),
                        size = new Vector2(right.X - left.X, TextSize + Label.LineSpacing),
                        colour = new Vector4(0, 0, 1, 0.25f),
                        textureLayer = -1
                    };
                    var temp = Utils.Clip(highlightQuad, ViewPort);
                    temp.position += visualOffset;
                    renderer.AddInstance(temp);
                }
                else
                {
                    var startIndex = globalIndex < globalAnchor ? caretIndex : selectionAnchorIndex;
                    var startLine = globalIndex < globalAnchor ? caretLine : selectionAnchorLine;
                    var endIndex = globalIndex < globalAnchor ? selectionAnchorIndex : caretIndex;
                    var endLine = globalIndex < globalAnchor ? selectionAnchorLine : caretLine;
                    for (int i = startLine; i <= endLine; i++)
                    {
                        if (i == startLine)
                        {
                            var left = label.FindCaretPosFromIndex(startIndex, i);
                            var right = label.FindCaretPosFromIndex(label.FindLineEndIndex(i), i);
                            var result = new UIQuad
                            {
                                position = new Vector2((left.X + right.X) * 0.5f, (left.Y + right.Y) * 0.5f),
                                size = new Vector2(right.X - left.X, TextSize + Label.LineSpacing),
                                colour = new Vector4(0, 0, 1, 0.25f),
                                textureLayer = -1
                            };
                            var temp = Utils.Clip(result, ViewPort);
                            temp.position += visualOffset;
                            renderer.AddInstance(temp);
                        }
                        else if (i == endLine)
                        {
                            var left = label.FindCaretPosFromIndex(0, i);
                            var right = label.FindCaretPosFromIndex(endIndex, i);
                            var result = new UIQuad
                            {
                                position = new Vector2((left.X + right.X) * 0.5f, (left.Y + right.Y) * 0.5f),
                                size = new Vector2(right.X - left.X, TextSize + Label.LineSpacing),
                                colour = new Vector4(0, 0, 1, 0.25f),
                                textureLayer = -1
                            };
                            var temp = Utils.Clip(result, ViewPort);
                            temp.position += visualOffset;
                            renderer.AddInstance(temp);
                        }
                        else
                        {
                            renderer.AddInstance(FullLineHighlight(i));
                        }
                    }
                }
            }
            catch (ArgumentOutOfRangeException ex)
            {
                Console.WriteLine($"Caret line: {caretLine}");
                Console.WriteLine($"Caret index: {caretIndex}");
                Console.WriteLine($"Anchor line: {selectionAnchorLine}");
                Console.WriteLine($"Anchor index: {selectionAnchorIndex}");
                Console.WriteLine($"Global caret: {GlobalCaretIndex}");
                Console.WriteLine($"Global anchor: {GlobalAnchorIndex}");
                Console.WriteLine($"Total lines: {TotalLines}");
                Console.WriteLine($"Text length: {Text.Length}");
                Console.WriteLine($"Exception: {ex.StackTrace}");
            }
        }

        private UIQuad FullLineHighlight(int line)
        {
            var left = label.FindCaretPosFromIndex(0, line);
            var right = label.FindCaretPosFromIndex(label.FindLineEndIndex(line), line);
            var visualOffset = Canvas.AnchorTypeOffsets[(int)Anchor](Canvas.CanvasSize, this);
            var result = new UIQuad
            {
                position = new Vector2((left.X + right.X) * 0.5f, (left.Y + right.Y) * 0.5f),
                size = new Vector2(right.X - left.X, TextSize + Label.LineSpacing),
                colour = new Vector4(0, 0, 1, 0.25f),
                textureLayer = -1
            };
            var temp = Utils.Clip(result, ViewPort);
            temp.position += visualOffset;
            return temp;
        }

        /// <summary>
        /// Inserts the entered character at the caret position, replacing any selected text.
        /// </summary>
        /// <param name="e">The text input event.</param>
        public override void OnTextInput(TextInputEventArgs e)
        {
            if (!IsVisible || !IsFocused) return;
            base.OnTextInput(e);
            var character = (char)e.Unicode;
            if (IsSelecting)
            {
                var range = SelectedRange;
                CollapseSelectionLeft();
                RemoveCharacter(range);
            }
            var sb = new StringBuilder(Text);
            sb.Insert(Math.Clamp(SubstringStartIndex, 0, Text.Length), character);
            caretIndex++;
            CollapseSelectionRight();
            var visualOffset = Canvas.AnchorTypeOffsets[(int)Anchor](Canvas.CanvasSize, this).X;
            desiredX = label.FindCaretPosFromIndex(caretIndex, caretLine).X + visualOffset;
            // desiredColumn = caretIndex;
            Text = sb.ToString();
            label.ForceUpdateGlyphs();
            UpdateCaretPosition();
            ApplyAutoScroll();
            SetCaretVisible();
        }

        /// <summary>
        /// Handles keyboard input for text editing, caret navigation, selection, and shortcuts.
        /// In multiline mode, Enter inserts a newline; in single-line mode, it releases focus
        /// and raises <see cref="OnEnterPressed"/>.
        /// </summary>
        /// <param name="e">The keyboard event.</param>
        public override void OnKeyDown(KeyboardKeyEventArgs e)
        {
            if (!IsVisible || !IsFocused) return;
            base.OnKeyDown(e);
            if (e.Key == Keys.Enter)
            {
                if (Mode == TextFieldMode.MultiLine)
                {
                    if (IsSelecting)
                    {
                        var range = SelectedRange;
                        CollapseSelectionLeft();
                        RemoveCharacter(range);
                    }
                    var sb = new StringBuilder(Text);
                    sb.Insert(GlobalCaretIndex, '\n');
                    caretIndex = 0;
                    var visualOffset = Canvas.AnchorTypeOffsets[(int)Anchor](Canvas.CanvasSize, this).X;
                    desiredX = label.FindCaretPosFromIndex(caretIndex, caretLine).X + visualOffset;
                    caretLine++;
                    CollapseSelectionRight();
                    Text = sb.ToString();
                    label.ForceUpdateGlyphs();
                }
                else if (Mode == TextFieldMode.SingleLine)
                {
                    UICanvas.FocusedComponent = null;
                    OnEnterPressed?.Invoke();
                    return;
                }
            }
            else if (e.Key == Keys.Tab)
            {
                if (IsSelecting)
                {
                    var range = SelectedRange;
                    CollapseSelectionLeft();
                    RemoveCharacter(range);
                }
                var sb = new StringBuilder(Text);
                sb.Insert(GlobalCaretIndex, '\t');
                caretIndex++;
                var visualOffset = Canvas.AnchorTypeOffsets[(int)Anchor](Canvas.CanvasSize, this).X;
                desiredX = label.FindCaretPosFromIndex(caretIndex, caretLine).X + visualOffset;
                // desiredColumn = caretIndex;
                CollapseSelectionRight();
                Text = sb.ToString();
                label.ForceUpdateGlyphs();
            }
            else if (e.Key == Keys.Backspace)
            {
                bool canDelete = IsSelecting || caretIndex > 0 || caretLine > 0;
                if (!IsSelecting || e.Shift) MoveLeft();
                var range = SelectedRange;
                CollapseSelectionLeft();
                if (canDelete)
                {
                    RemoveCharacter(Math.Max(1, range));
                }
            }
            else if (e.Key == Keys.Delete)
            {
                RemoveCharacter(Math.Max(1, SelectedRange));
                CollapseSelectionLeft();
            }
            else if (e.Key == Keys.Up)
            {
                if (!IsSelecting || e.Shift) MoveUp();
                if (!e.Shift) CollapseSelectionLeft();
            }
            else if (e.Key == Keys.Down)
            {
                if (!IsSelecting || e.Shift) MoveDown();
                if (!e.Shift) CollapseSelectionRight();
            }
            else if (e.Key == Keys.Left)
            {
                if (!IsSelecting || e.Shift) MoveLeft();
                if (!e.Shift) CollapseSelectionLeft();
            }
            else if (e.Key == Keys.Right)
            {
                if (!IsSelecting || e.Shift) MoveRight();
                if (!e.Shift) CollapseSelectionRight();
            }
            HandleTextEditShortcuts(e);
            UpdateCaretPosition();
            ApplyAutoScroll();
            SetCaretVisible();
        }

        /// <summary>
        /// Scrolls the text when the pointer is over the field and scrolling can continue
        /// in the requested direction.
        /// </summary>
        /// <param name="mouse">The current mouse state.</param>
        /// <returns>
        /// <see langword="true"/> if the text field consumes the scroll input; otherwise,
        /// <see langword="false"/>.
        /// </returns>
        public override bool OnMouseWheel(MouseState mouse)
        {
            if (!WithinBounds(mouse) || !IsVisible) return base.OnMouseWheel(mouse);
            bool consumesScroll = ConsumesScroll(mouse);

            if (consumesScroll)
            {
                ScrollOffset = new Vector2(ScrollOffset.X - mouse.ScrollDelta.X * ScrollBar.scrollSensitivity, ScrollOffset.Y - mouse.ScrollDelta.Y * ScrollBar.scrollSensitivity);
                UpdateLabelOrigin();
            }
            return consumesScroll;
        }

        private bool ConsumesScroll(MouseState mouse)
        {
            float dy = mouse.ScrollDelta.Y;
            float dx = mouse.ScrollDelta.X;

            if (Math.Abs(dy) >= Math.Abs(dx))
            {
                if (dy > 0)
                    return ScrollOffset.Y > 0;

                if (dy < 0)
                    return ScrollOffset.Y < MaxScroll.Y;
            }
            else
            {
                if (dx > 0)
                    return ScrollOffset.X > 0;

                if (dx < 0)
                    return ScrollOffset.X < MaxScroll.X;
            }

            return false;
        }

        /// <summary>
        /// Sets keyboard focus and positions the caret at the pointer location.
        /// </summary>
        /// <param name="mouse">The current mouse state.</param>
        /// <returns>
        /// <see langword="true"/> if the pointer is within the visible text field.
        /// </returns>
        public override bool OnClickDown(MouseState mouse)
        {
            if (!WithinBounds(mouse) || !IsVisible) return base.OnClickDown(mouse);
            IsClicked = true;
            var visualOffset = Canvas.AnchorTypeOffsets[(int)Anchor](Canvas.CanvasSize, this);
            Vector2 convertedMouse = Canvas.ConvertMouseScreenCoords(mouse.Position) - visualOffset;
            UICanvas.SetFocus(this);
            caretLine = label.FindLineFromPos(mouse);
            caretIndex = convertedMouse.X <= label.Bounds.Z ? label.FindCaretIndexFromPos(mouse) : label.FindLineEndIndex(caretLine);
            desiredX = label.FindCaretPosFromIndex(caretIndex, caretLine).X + visualOffset.X;
            selectionAnchorIndex = caretIndex;
            selectionAnchorLine = caretLine;
            UpdateCaretPosition();
            SetCaretVisible();

            return true;
        }

        /// <summary>
        /// Updates the caret position while the pointer is dragged across the text field.
        /// Sets the mouse cursor to an I-beam when hovering over the field.
        /// </summary>
        /// <param name="mouse">The current mouse state.</param>
        /// <returns>
        /// <see langword="true"/> if the pointer is being used to select text; otherwise,
        /// the result of the base implementation.
        /// </returns>
        public override bool OnMouseMove(MouseState mouse)
        {
            if (IsVisible && WithinBounds(mouse))
            {
                Canvas.SetCursor(MouseCursor.IBeam);
            }
            if (IsClicked)
            {
                var visualOffset = Canvas.AnchorTypeOffsets[(int)Anchor](Canvas.CanvasSize, this);
                Vector2 convertedMouse = Canvas.ConvertMouseScreenCoords(mouse.Position) - visualOffset;
                caretLine = label.FindLineFromPos(mouse);
                caretIndex = convertedMouse.X <= label.Bounds.Z ? label.FindCaretIndexFromPos(mouse) : label.FindLineEndIndex(caretLine);
                desiredX = label.FindCaretPosFromIndex(caretIndex, caretLine).X + visualOffset.X;
                // desiredColumn = caretIndex;
                UpdateCaretPosition();
                ApplyAutoScroll();
                return true;
            }
            return base.OnMouseMove(mouse);
        }

        /// <summary>
        /// Ends the current pointer selection operation.
        /// </summary>
        /// <param name="mouse">The current mouse state.</param>
        /// <returns>
        /// <see langword="true"/> if the pointer is within the visible text field.
        /// </returns>
        public override bool OnClickUp(MouseState mouse)
        {
            IsClicked = false;
            return WithinBounds(mouse) && IsVisible;
        }

        /// <summary>
        /// Updates caret blinking and adjusts the caret position while selecting text
        /// beyond the text field's viewport.
        /// </summary>
        /// <param name="deltaTime">The elapsed time since the previous update.</param>
        /// <param name="mouse">The current mouse state.</param>
        /// <param name="keyboard">The current keyboard state.</param>
        public override void OnUpdate(float deltaTime, MouseState mouse, KeyboardState keyboard)
        {
            base.OnUpdate(deltaTime, mouse, keyboard);
            var convertedMouse = Canvas.ConvertMouseScreenCoords(mouse.Position);
            var visualOffset = Canvas.AnchorTypeOffsets[(int)Anchor](Canvas.CanvasSize, this);
            convertedMouse -= visualOffset;
            var view = ViewPort;
            if (IsClicked)
            {
                if (IsClicked && convertedMouse.X < view.X)
                {
                    caretIndex = Math.Max(0, caretIndex - 1);
                    UpdateCaretPosition();
                    ApplyAutoScroll();
                }
                if (convertedMouse.Y > view.W)
                {
                    caretLine = Math.Max(0, caretLine - 1);
                    UpdateCaretPosition();
                    ApplyAutoScroll();
                }
                if (convertedMouse.X > view.Z)
                {
                    caretIndex = Math.Min(label.FindLineEndIndex(caretLine), caretIndex + 1);
                    UpdateCaretPosition();
                    ApplyAutoScroll();
                }
                if (convertedMouse.Y < view.Y)
                {
                    caretLine = Math.Min(label.TotalLines - 1, caretLine + 1);
                    UpdateCaretPosition();
                    ApplyAutoScroll();
                }
            }
            UpdateBlinkTime(deltaTime);
        }

        /// <summary>
        /// Submits the text field background, text, selection highlight, and visible caret
        /// to the renderer.
        /// </summary>
        /// <param name="renderer">The renderer receiving the text field data.</param>
        public override void SubmitData(Renderer renderer)
        {
            if (!IsVisible) return;
            if (Colour.W > 0) base.SubmitData(renderer);
            if (label.Colour.W <= 0) return;
            var visualOffset = Canvas.AnchorTypeOffsets[(int)Anchor](Canvas.CanvasSize, this);
            if (ClipBounds.HasValue)
            {
                var clippingArea = ClipBounds.Value;
                label.ClipBounds = new Vector4(Math.Max(ViewPort.X, clippingArea.X), Math.Max(ViewPort.Y, clippingArea.Y), Math.Min(ViewPort.Z, clippingArea.Z), Math.Min(ViewPort.W, clippingArea.W));
            }
            else
            {
                label.ClipBounds = ViewPort;
            }
            label.SubmitData(renderer);
            SubmitHighlightData(renderer);
            if (CaretVisible)
            {
                if (ClipBounds.HasValue)
                {
                    var clippingArea = ClipBounds.Value;
                    var clip = new Vector4(Math.Max(ViewPort.X, clippingArea.X), Math.Max(ViewPort.Y, clippingArea.Y), Math.Min(ViewPort.Z, clippingArea.Z), Math.Min(ViewPort.W, clippingArea.W));
                    var temp = Utils.Clip(caret, clip);
                    temp.position += visualOffset;
                    renderer.AddInstance(temp);
                }
                else
                {
                    var temp = Utils.Clip(caret, ViewPort);
                    temp.position += visualOffset;
                    renderer.AddInstance(temp);
                }
            }
        }
    }
}