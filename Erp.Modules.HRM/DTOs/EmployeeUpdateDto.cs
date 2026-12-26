using Erp.Modules.HRM.Enums;

namespace Erp.Modules.HRM.DTOs
{
    public class EmployeeUpdateDto
    {
        public int Id { get; set; }
        public string EmployeeCode { get; set; } = string.Empty;
        public string FullName { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string? Phone { get; set; }
        public int CompanyId { get; set; }
        public int DepartmentId { get; set; }
        public int DesignationId { get; set; }
        public int? EmpManagerId { get; set; }
        public EmployeeLevel Level { get; set; }
        /// <summary>Null leaves what is recorded (also for duty type and gender).</summary>
        public EmployeeType? EmployeeType { get; set; }
        public DutyType? DutyType { get; set; }
        public Gender? Gender { get; set; }
        public DateTime JoiningDate { get; set; }
        public bool IsActive { get; set; }
        public string? UpdatedBy { get; set; }
    }
}
