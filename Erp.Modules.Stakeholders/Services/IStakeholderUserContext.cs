namespace Erp.Modules.Stakeholders.Services
{
    /// <summary>Who is acting. Implemented in Erp.Web over HttpContext.</summary>
    public interface IStakeholderUserContext
    {
        Guid? UserId { get; }
        string? UserName { get; }
        bool HasPermission(string permission);
    }
}
