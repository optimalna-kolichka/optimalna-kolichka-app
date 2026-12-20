
using System.Text;
using CsvHelper;

namespace Basket.Infrastructure.Import;

public sealed class KzpCsvParser
{
    private static readonly string[] ExpectedHeaders =
    [
        "Населено място",
        "Търговски обект",
        "Наименование на продукта",
        "Код на продукта",
        "Категория",
        "Цена на дребно",
        "Цена в промоция"
    ];

    public void ReadRows(
        Stream csvStream,
        Action<KzpCsvRow> onValidRow,
        Action<string> onRejected)
    {
        var headerBytes = ReadHeaderLine(csvStream);
        var separator = DetectSeparator(headerBytes);

        using var replayStream = new PrefixStream(headerBytes, csvStream);

        var options = CsvReaderOptions.Default with
        {
            Separator = separator,
            HasHeader = true,
            TrimWhitespace = true,
            SkipEmptyLines = true
        };

        using var csv = CsvReader.Create(
            replayStream,
            options,
            leaveOpen: true);

        var headers = csv.Headers;

        if (!headers.SequenceEqual(ExpectedHeaders))
        {
            throw new InvalidDataException("Invalid KZP CSV header.");
        }

        while (csv.Read())
        {
            if (csv.FieldCount != 7)
            {
                onRejected("Incorrect number of columns");
                continue;
            }

            try
            {
                var row = new KzpCsvRow
                {
                    Ekatte = NormalizeEkatte(csv.GetString(0)),
                    StoreName = csv.GetString(1).Trim(),
                    ProductName = csv.GetString(2).Trim(),
                    ProductCode = csv.GetString(3).Trim(),
                    Category = csv.GetString(4).Trim(),
                    RetailPrice = csv.GetString(5).Trim(),
                    PromoPrice = csv.GetString(6).Trim()
                };

                onValidRow(row);
            }
            catch (CsvFormatException)
            {
                onRejected("Malformed CSV line");
            }
        }
    }

    private static byte[] ReadHeaderLine(Stream stream)
    {
        using var buffer = new MemoryStream();

        int value;

        while ((value = stream.ReadByte()) != -1)
        {
            buffer.WriteByte((byte)value);

            if (value == '\n')
                break;

            if (buffer.Length > 65536)
                throw new InvalidDataException("CSV header is too long.");
        }

        if (buffer.Length == 0)
            throw new InvalidDataException("CSV file is empty.");

        return buffer.ToArray();
    }

    private static char DetectSeparator(byte[] headerBytes)
    {
        var header = Encoding.UTF8
            .GetString(headerBytes)
            .TrimStart('\uFEFF')
            .TrimEnd('\r', '\n');

        foreach (var separator in new[] { ',', ';' })
        {
            var columns = header
                .Split(separator)
                .Select(column => column.Trim().Trim('"'))
                .ToArray();

            if (columns.SequenceEqual(ExpectedHeaders))
                return separator;
        }

        throw new InvalidDataException(
            "Could not detect CSV separator or invalid KZP CSV header.");
    }

    public KzpCsvParseResult Parse(Stream csvStream)
    {
        var rows = new List<KzpCsvRow>();
        var rejected = new Dictionary<string, int>();

        ReadRows(
            csvStream,
            row => rows.Add(row),
            reason =>
            {
                rejected[reason] =
                    rejected.GetValueOrDefault(reason) + 1;
            });

        return new KzpCsvParseResult(rows, rejected);
    }

    private sealed class PrefixStream : Stream
    {
        private readonly byte[] _prefix;
        private readonly Stream _inner;
        private int _position;

        public PrefixStream(byte[] prefix, Stream inner)
        {
            _prefix = prefix;
            _inner = inner;
        }

        public override bool CanRead => _inner.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => false;

        public override long Length =>
            throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var copied = CopyPrefix(buffer.AsSpan(offset, count));

            if (copied == count)
                return copied;

            return copied + _inner.Read(
                buffer,
                offset + copied,
                count - copied);
        }

        public override int Read(Span<byte> buffer)
        {
            var copied = CopyPrefix(buffer);

            if (copied == buffer.Length)
                return copied;

            return copied + _inner.Read(buffer[copied..]);
        }

        private int CopyPrefix(Span<byte> buffer)
        {
            var remaining = _prefix.Length - _position;
            var count = Math.Min(remaining, buffer.Length);

            if (count <= 0)
                return 0;

            _prefix.AsSpan(_position, count).CopyTo(buffer);
            _position += count;

            return count;
        }

        public override int ReadByte()
        {
            if (_position < _prefix.Length)
                return _prefix[_position++];

            return _inner.ReadByte();
        }

        public override void Flush() { }

        public override long Seek(long offset, SeekOrigin origin) =>
            throw new NotSupportedException();

        public override void SetLength(long value) =>
            throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException();
    }
    /// <summary>FR-02 (б): кодът се чете като число и се записва с 5 цифри.</summary>
    private static string NormalizeEkatte(string value)
    {
        var ekatte = value.Trim();

        if (ekatte.Length == 0 || !ekatte.All(char.IsAsciiDigit))
            return ekatte;

        var digits = ekatte.TrimStart('0');

        // Повече от 5 значещи цифри не е код по ЕКАТТЕ; валидаторът го отхвърля.
        return digits.Length > 5 ? ekatte : digits.PadLeft(5, '0');
    }
}
