namespace Erp.Modules.Stakeholders.Entities
{
    /// <summary>A business rule was broken. The message is safe to show to the user.</summary>
    public class StakeholderDomainException : Exception
    {
        public StakeholderDomainException(string message) : base(message) { }
    }

    internal static class Text
    {
        public static string Required(string? text, string what, int max) =>
            Optional(text, what, max) ?? throw new StakeholderDomainException($"{what} is required.");

        public static string? Optional(string? text, string what, int max)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var t = text.Trim();
            if (t.Length > max) throw new StakeholderDomainException($"{what} can be up to {max} characters.");
            return t;
        }

        public static string Reason(string? reason, string what)
        {
            var r = (reason ?? "").Trim();
            if (r.Length < 3) throw new StakeholderDomainException($"A reason is required to {what}.");
            if (r.Length > 300) throw new StakeholderDomainException("The reason can be up to 300 characters.");
            return r;
        }
    }
}
