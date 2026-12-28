namespace PSTextMate.Pager;

/// <summary>Incrementally decodes legacy VT keys and Kitty CSI u events without blocking for the next byte.</summary>
internal sealed class VtKeyboardDecoder {
    private readonly StringBuilder _escape = new();
    private readonly Queue<ConsoleKeyInfo> _pending = new();
    private long _lastInput;

    internal bool TryRead(Func<char?> read, out ConsoleKeyInfo key) {
        if (_pending.TryDequeue(out key))
            return true;
        for (int count = 0; count < 64; count++) {
            if (read() is not char value) {
                if (_escape.Length == 0 || Environment.TickCount64 - _lastInput < 50)
                    return false;
                bool standalone = _escape.Length == 1;
                _escape.Clear();
                if (!standalone)
                    return false;
                key = CharacterKey('\u001b');
                return true;
            }
            if (_escape.Length == 0 && value != '\u001b') {
                key = CharacterKey(value);
                return true;
            }
            _lastInput = Environment.TickCount64;
            if (_escape.Length == 1 && value is not ('[' or 'O')) {
                _escape.Clear();
                if (value == '\u001b') {
                    _escape.Append(value);
                    key = CharacterKey('\u001b');
                }
                else {
                    key = CharacterKey(value, alt: true);
                }
                return true;
            }
            _escape.Append(value);
            if (_escape.Length == 1 || _escape.Length == 2 && value is '[' or 'O')
                continue;
            if (_escape.Length > 2 && value < '@' && _escape.Length < 128)
                continue;
            string sequence = _escape.ToString();
            _escape.Clear();
            if (TryDecode(sequence.AsSpan(1), out key))
                return true;
        }
        return false;
    }

    private bool TryDecode(ReadOnlySpan<char> sequence, out ConsoleKeyInfo key) {
        key = default;
        if (sequence.Length < 2 || sequence[0] is not ('[' or 'O'))
            return false;
        char final = sequence[^1];
        ReadOnlySpan<char> fields = sequence[1..^1];
        ReadOnlySpan<char> codes = Take(ref fields, ';');
        ReadOnlySpan<char> modifiers = Take(ref fields, ';');
        int flags = 0;
        if (!modifiers.IsEmpty) {
            if (!Number(Take(ref modifiers, ':'), out int encoded) || encoded < 1)
                return false;
            flags = encoded - 1;
            // A repeat is another press. Releases must never trigger navigation or editing.
            if (!modifiers.IsEmpty && !modifiers.SequenceEqual("1") && !modifiers.SequenceEqual("2"))
                return false;
        }
        bool shift = (flags & 1) != 0;
        bool alt = (flags & 2) != 0;
        bool control = (flags & 4) != 0;
        if (final != 'u') {
            ConsoleKey special = Navigation(final, codes);
            if (special == 0)
                return false;
            key = new ConsoleKeyInfo('\0', special, shift, alt, control);
            return true;
        }
        if (!Number(Take(ref codes, ':'), out int code) || !Rune.IsValid(code))
            return false;
        if (shift && Number(Take(ref codes, ':'), out int shifted) && Rune.IsValid(shifted))
            code = shifted;
        if (!fields.IsEmpty) {
            // Associated text can contain several Unicode scalars, including combining marks.
            foreach (Range part in fields.Split(':')) {
                if (!Number(fields[part], out int scalar) || !Rune.IsValid(scalar) || Rune.IsControl(new Rune(scalar))) {
                    _pending.Clear();
                    return false;
                }
                QueueText(scalar, shift, alt, control);
            }
            return _pending.TryDequeue(out key);
        }
        if (code is >= 57344 and <= 63743) {
            ConsoleKey special = code switch {
                57414 => ConsoleKey.Enter,
                57417 => ConsoleKey.LeftArrow,
                57418 => ConsoleKey.RightArrow,
                57419 => ConsoleKey.UpArrow,
                57420 => ConsoleKey.DownArrow,
                57421 => ConsoleKey.PageUp,
                57422 => ConsoleKey.PageDown,
                57423 => ConsoleKey.Home,
                57424 => ConsoleKey.End,
                57426 => ConsoleKey.Delete,
                _ => 0
            };
            if (special == 0)
                return false;
            key = new ConsoleKeyInfo('\0', special, shift, alt, control);
            return true;
        }
        if (shift && code is >= 'a' and <= 'z')
            code -= 32;
        QueueText(code, shift, alt, control);
        return _pending.TryDequeue(out key);
    }

    private void QueueText(int scalar, bool shift, bool alt, bool control) {
        Span<char> characters = stackalloc char[2];
        int count = new Rune(scalar).EncodeToUtf16(characters);
        for (int i = 0; i < count; i++)
            _pending.Enqueue(CharacterKey(characters[i], shift, alt, control));
    }

    private static bool Number(ReadOnlySpan<char> text, out int value) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);

    private static ReadOnlySpan<char> Take(ref ReadOnlySpan<char> text, char delimiter) {
        int position = text.IndexOf(delimiter);
        ReadOnlySpan<char> result = position < 0 ? text : text[..position];
        text = position < 0 ? [] : text[(position + 1)..];
        return result;
    }

    private static ConsoleKeyInfo CharacterKey(char value, bool shift = false, bool alt = false, bool control = false) {
        bool legacyControl = value is >= '\u0001' and <= '\u001a' and not ('\r' or '\n' or '\b' or '\t');
        ConsoleKey key = value switch {
            '\r' or '\n' => ConsoleKey.Enter,
            '\b' or '\u007f' => ConsoleKey.Backspace,
            '\u001b' => ConsoleKey.Escape,
            ' ' => ConsoleKey.Spacebar,
            _ when legacyControl => (ConsoleKey)(value + 64),
            _ when char.IsAsciiLetter(value) => (ConsoleKey)char.ToUpperInvariant(value),
            _ => 0
        };
        return new ConsoleKeyInfo(value, key, shift || char.IsAsciiLetterUpper(value), alt, control || legacyControl);
    }

    private static ConsoleKey Navigation(char final, ReadOnlySpan<char> codes) {
        if (final == '~') {
            return codes switch {
                "1" or "7" => ConsoleKey.Home,
                "4" or "8" => ConsoleKey.End,
                "3" => ConsoleKey.Delete,
                "5" => ConsoleKey.PageUp,
                "6" => ConsoleKey.PageDown,
                _ => 0
            };
        }
        if (!codes.IsEmpty && !codes.SequenceEqual("1"))
            return 0;
        return final switch {
            'A' => ConsoleKey.UpArrow,
            'B' => ConsoleKey.DownArrow,
            'C' => ConsoleKey.RightArrow,
            'D' => ConsoleKey.LeftArrow,
            'H' => ConsoleKey.Home,
            'F' => ConsoleKey.End,
            _ => 0
        };
    }
}
