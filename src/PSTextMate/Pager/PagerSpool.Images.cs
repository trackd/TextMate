using System.Runtime.InteropServices;

namespace PSTextMate.Pager;

internal sealed partial class PagerSpool {
    private const int ImageEntrySize = 36;
    private FileStream? _images;
    private int _imageCount;
    private int _cachedImageIndex = -1;
    private TerminalImage? _cachedImage;
    public int ImageCount => Volatile.Read(ref _imageCount);
    internal string? ImageHistoryPath => _images?.Name;
    internal long CachedImageBytes => (_cachedImage?.Payload.Length ?? 0) * 2L;

    private void AppendImages(HighlightedDocument document) {
        if (document.Images.IsEmpty)
            return;
        _images ??= CreateFile();
        Span<byte> entry = stackalloc byte[ImageEntrySize];
        // History stores one separator per logical line, including for CRLF input.
        int row = 0;
        long offset = _offset;
        for (int index = 0; index < document.Images.Length; index++) {
            _cancellation.ThrowIfCancellationRequested();
            TextBounds bounds = document.GetImageBounds(index);
            while (row < bounds.Row)
                offset += document.Lines.Span[row++].Length + 1L;
            while (row > bounds.Row)
                offset -= document.Lines.Span[--row].Length + 1L;
            TerminalImage image = document.Images.Span[index].Image;
            long position = _data.Length;
            _data.Position = position;
            _data.Write(MemoryMarshal.AsBytes(image.Payload.Span));
            entry.Clear();
            BitConverter.TryWriteBytes(entry, offset);
            BitConverter.TryWriteBytes(entry[8..], bounds.Column);
            BitConverter.TryWriteBytes(entry[12..], bounds.Width);
            BitConverter.TryWriteBytes(entry[16..], bounds.Height);
            BitConverter.TryWriteBytes(entry[20..], position);
            BitConverter.TryWriteBytes(entry[28..], image.Payload.Length);
            BitConverter.TryWriteBytes(entry[32..], (int)image.Protocol);
            _images.Position = (long)_imageCount * ImageEntrySize;
            _images.Write(entry);
            _imageCount++;
        }
    }

    private void ReadImageEntry(int index, Span<byte> entry) {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, _imageCount);
        _cancellation.ThrowIfCancellationRequested();
        _images!.Position = (long)index * ImageEntrySize;
        _images.ReadExactly(entry);
    }

    public TextBounds GetImageBounds(int index) {
        lock (_gate) {
            Span<byte> entry = stackalloc byte[ImageEntrySize];
            ReadImageEntry(index, entry);
            return new(BitConverter.ToInt32(entry[8..]), LineAt(BitConverter.ToInt64(entry)),
                BitConverter.ToInt32(entry[12..]), BitConverter.ToInt32(entry[16..]));
        }
    }

    public TerminalImage ReadImage(int index) {
        lock (_gate) {
            Span<byte> entry = stackalloc byte[ImageEntrySize];
            ReadImageEntry(index, entry);
            if (_cachedImageIndex == index && _cachedImage is not null)
                return _cachedImage;
            int length = BitConverter.ToInt32(entry[28..]);
            char[] payload = new char[length];
            _data.Position = BitConverter.ToInt64(entry[20..]);
            _data.ReadExactly(MemoryMarshal.AsBytes(payload.AsSpan()));
            var image = new TerminalImage(BitConverter.ToInt32(entry[12..]), BitConverter.ToInt32(entry[16..]), payload,
                (TerminalImageProtocol)BitConverter.ToInt32(entry[32..]));
            _cachedImage = length <= CacheBudget / sizeof(char) ? image : null;
            _cachedImageIndex = _cachedImage is null ? -1 : index;
            return image;
        }
    }
}
