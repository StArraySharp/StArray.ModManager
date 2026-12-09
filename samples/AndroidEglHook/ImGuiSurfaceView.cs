// Adapted from the ImGui4NET Android project template. See ImGui4NET-LICENSE.txt.
using System;
using Android.Content;
using Android.Text;
using Android.Views;
using Android.Views.InputMethods;
using ICharSequence = Java.Lang.ICharSequence;

namespace AndroidEglHook;

public sealed class ImGuiSurfaceView : SurfaceView
{
    private readonly Action<string> _commitText;
    private readonly Action<Keycode, int> _pressKey;
    private readonly InputMethodManager? _ime;
    private EditorConnection? _connection;
    private bool _imeWanted, _multiline, _password;
    private uint _editorId;

    public ImGuiSurfaceView(Context context, Action<string> commitText, Action<Keycode, int> pressKey)
        : base(context)
    {
        _commitText = commitText;
        _pressKey = pressKey;
        _ime = context.GetSystemService(Context.InputMethodService) as InputMethodManager;
        Focusable = FocusableInTouchMode = true;
    }

    public void SetImeWanted(bool wanted, bool multiline, bool password = false, uint editorId = 0)
    {
        if (wanted == _imeWanted && (!wanted || multiline == _multiline && password == _password && editorId == _editorId))
            return;

        _editorId = editorId;
        _imeWanted = wanted;
        _multiline = multiline;
        _password = password;
        RetireConnection();
        if (!wanted)
        {
            if (WindowToken is { } token)
                _ime?.HideSoftInputFromWindow(token, HideSoftInputFlags.None);
            return;
        }

        RequestFocus();
        _ime?.RestartInput(this);
        Post(() =>
        {
            if (_imeWanted && HasFocus)
                _ime?.ShowSoftInput(this, ShowFlags.Implicit);
        });
    }

    public override bool OnCheckIsTextEditor() => _imeWanted;

    protected override void OnFocusChanged(bool gainFocus, FocusSearchDirection direction,
        global::Android.Graphics.Rect? previouslyFocusedRect)
    {
        base.OnFocusChanged(gainFocus, direction, previouslyFocusedRect);
        if (!gainFocus) SetImeWanted(false, false);
    }

    public override bool DispatchKeyEvent(KeyEvent? e)
    {
        // Physical keys are delivered to the focused view. Soft keys arrive through the connection.
        if (e is not null && (e.Flags & KeyEventFlags.SoftKeyboard) == 0 &&
            _connection?.SendKeyEvent(e) == true)
            return true;
        return base.DispatchKeyEvent(e);
    }

    public override IInputConnection? OnCreateInputConnection(EditorInfo? outAttrs)
    {
        if (!_imeWanted || outAttrs is null)
            return null;

        outAttrs.InputType = InputTypes.ClassText | (_multiline ? InputTypes.TextFlagMultiLine : 0) |
            (_password ? InputTypes.TextVariationPassword | InputTypes.TextFlagNoSuggestions : 0);
        outAttrs.ImeOptions = ImeFlags.NoExtractUi | ImeFlags.NoFullscreen |
            (_multiline ? ImeFlags.NoEnterAction | (ImeFlags)ImeAction.None : (ImeFlags)ImeAction.Done) |
            (_password && OperatingSystem.IsAndroidVersionAtLeast(26) ? ImeFlags.NoPersonalizedLearning : 0);
        outAttrs.InitialSelStart = outAttrs.InitialSelEnd = 0;
        RetireConnection();
        return _connection = new EditorConnection(this);
    }

    private void RetireConnection()
    {
        // Ignore late callbacks and discard drafts when switching or leaving editors.
        EditorConnection? previous = _connection;
        _connection = null;
        previous?.ClearDraft();
    }

    // The virtual document contains only the IME draft; ImGui owns committed text and its cursor.
    private sealed class EditorConnection(ImGuiSurfaceView view) : BaseInputConnection(view, true)
    {
        private int _batchDepth;
        private bool Active => ReferenceEquals(view._connection, this);

        public override bool BeginBatchEdit()
        {
            if (!Active)
                return false;
            ++_batchDepth;
            return true;
        }

        public override bool EndBatchEdit()
        {
            if (!Active || _batchDepth == 0)
                return false;
            --_batchDepth;
            UpdateSelection();
            return _batchDepth != 0;
        }

        public override bool SetComposingText(ICharSequence? text, int newCursorPosition) =>
            Active && Updated(base.SetComposingText(text, newCursorPosition));

        public override bool SetComposingRegion(int start, int end) =>
            Active && Updated(base.SetComposingRegion(start, end));

        public override bool SetSelection(int start, int end) =>
            Active && Updated(base.SetSelection(start, end));

        public override bool CommitText(ICharSequence? text, int newCursorPosition) =>
            Commit(text?.ToString());

        public override bool FinishComposingText() => Active && Commit(Editable?.ToString());

        public override void CloseConnection()
        {
            if (Active)
                view.RetireConnection();
            base.CloseConnection();
        }

        public void ClearDraft()
        {
            if (Editable is not { } draft)
                return;
            RemoveComposingSpans(draft);
            draft.Clear();
            Selection.SetSelection(draft, 0);
        }

        public override bool DeleteSurroundingText(int beforeLength, int afterLength) =>
            Delete(beforeLength, afterLength, codePoints: false);

        public override bool DeleteSurroundingTextInCodePoints(int beforeLength, int afterLength) =>
            Delete(beforeLength, afterLength, codePoints: true);

        public override bool PerformEditorAction(ImeAction actionCode) =>
            (actionCode is ImeAction.Done or ImeAction.None or ImeAction.ImeNull) && Enter(Keycode.Enter);

        public override bool SendKeyEvent(KeyEvent? e)
        {
            if (!Active || e is null || e.IsSystem || e.KeyCode == Keycode.Back || e.IsCtrlPressed || e.IsMetaPressed)
                return false;

            if (e.KeyCode is Keycode.Del or Keycode.ForwardDel or Keycode.Enter or Keycode.NumpadEnter)
            {
                int count = e.Action == KeyEventActions.Multiple ? Math.Max(1, e.RepeatCount) : 1;
                return e.Action == KeyEventActions.Up || e.KeyCode switch
                {
                    Keycode.Del => Delete(count, 0, codePoints: true),
                    Keycode.ForwardDel => Delete(0, count, codePoints: true),
                    _ => Enter(e.KeyCode, count),
                };
            }

            if (!OperatingSystem.IsAndroidVersionAtLeast(29) &&
                e.Action == KeyEventActions.Multiple && e.Characters is { Length: > 0 } characters)
                return Commit(characters);

            int codepoint = e.UnicodeChar;
            return System.Text.Rune.TryCreate(codepoint, out var rune) && !System.Text.Rune.IsControl(rune) &&
                (e.Action == KeyEventActions.Up || e.Action == KeyEventActions.Down && Commit(rune.ToString()));
        }

        private bool Commit(string? text)
        {
            if (!Active)
                return false;

            ClearDraft();
            if (!view._multiline && text is ("\n" or "\r" or "\r\n"))
                view._pressKey(Keycode.Enter, 1);
            else if (!string.IsNullOrEmpty(text))
                view._commitText(text);
            return Updated(true);
        }

        private bool Enter(Keycode key, int count = 1)
        {
            if (!FinishComposingText())
                return false;
            view._pressKey(key, count);
            return true;
        }

        private bool Delete(int before, int after, bool codePoints)
        {
            if (!Active || before < 0 || after < 0 || Editable is not { } draft)
                return false;

            if (draft.Length() == 0)
            {
                if (before > 0)
                    view._pressKey(Keycode.Del, before);
                if (after > 0)
                    view._pressKey(Keycode.ForwardDel, after);
                return true;
            }

            string text = draft.ToString()!;
            int start = Boundary(Selection.GetSelectionStart(draft));
            int end = Boundary(Selection.GetSelectionEnd(draft));
            int lower = Math.Min(start, end), upper = Math.Max(start, end);
            // Stay inside the draft and round UTF-16 deletions out to whole surrogate pairs.
            int left = Move(lower, before, -1), right = Move(upper, after, 1);
            if (right > upper)
                draft.Delete(upper, right);
            if (left < lower)
                draft.Delete(left, lower);
            return Updated(true);

            bool SplitsPair(int index) => index > 0 && index < text.Length && char.IsSurrogatePair(text, index - 1);

            int Boundary(int index)
            {
                index = Math.Clamp(index, 0, text.Length);
                return SplitsPair(index) ? index - 1 : index;
            }

            int Move(int index, int count, int direction)
            {
                while (count > 0 && (direction < 0 ? index > 0 : index < text.Length))
                {
                    index += direction;
                    --count;
                    if (SplitsPair(index))
                    {
                        index += direction;
                        if (!codePoints)
                            --count;
                    }
                }
                return index;
            }
        }

        private bool Updated(bool result)
        {
            if (result)
                UpdateSelection();
            return result;
        }

        private void UpdateSelection()
        {
            if (Active && _batchDepth == 0 && Editable is { } draft)
                view._ime?.UpdateSelection(view, Selection.GetSelectionStart(draft), Selection.GetSelectionEnd(draft),
                    GetComposingSpanStart(draft), GetComposingSpanEnd(draft));
        }
    }
}
