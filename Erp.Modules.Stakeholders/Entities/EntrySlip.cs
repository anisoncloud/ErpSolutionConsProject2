using Erp.Core;

namespace Erp.Modules.Stakeholders.Entities
{
    /// <summary>
    /// The deposit slip of an entry: a photo or a PDF. Kept in the database, not in the public uploads folder, because it shows bank
    /// details; it is only served through pages that check who is asking.
    /// </summary>
    public class EntrySlip : BaseEntity
    {
        public const int MaxBytes = 10 * 1024 * 1024;
        private EntrySlip() { }

        public int EntryId { get; private set; }
        public string FileName { get; private set; } = string.Empty;
        public string ContentType { get; private set; } = string.Empty;
        public byte[] Content { get; private set; } = Array.Empty<byte>();

        public static EntrySlip Create(int entryId, string? fileName, byte[] content, string? by)
        {
            var slip = new EntrySlip { EntryId = entryId, CreatedBy = by };
            slip.Replace(fileName, content, by);
            return slip;
        }

        public void Replace(string? fileName, byte[] content, string? by)
        {
            var (type, extension) = Check(content);
            // The name is only a label: the extension comes from the content, never from the uploader.
            var name = Path.GetFileNameWithoutExtension((fileName ?? "").Replace('\\', '/').Split('/')[^1]).Trim();
            name = new string(name.Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_').ToArray()).Trim();
            FileName = (name.Length == 0 ? "slip" : name.Length > 80 ? name[..80] : name) + extension;
            ContentType = type;
            Content = content;
            UpdatedBy = by;
            UpdatedAt = DateTime.UtcNow;
        }

        /// <summary>Decides the kind by the first bytes, so a renamed web page or program is refused.</summary>
        public static (string ContentType, string Extension) Check(byte[]? c)
        {
            if (c is null || c.Length == 0) throw new StakeholderDomainException("Attach the deposit slip (a photo or a PDF).");
            if (c.Length > MaxBytes) throw new StakeholderDomainException("The slip can be up to 10 MB.");
            if (c.AsSpan().StartsWith(new byte[] { 0xFF, 0xD8, 0xFF })) return ("image/jpeg", ".jpg");
            if (c.AsSpan().StartsWith(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A })) return ("image/png", ".png");
            if (c.AsSpan().StartsWith("%PDF-"u8)) return ("application/pdf", ".pdf");
            throw new StakeholderDomainException("The slip must be a JPG or PNG photo, or a PDF.");
        }
    }
}
