using Erp.Modules.HRM.Enums;
using System.ComponentModel.DataAnnotations;

namespace Erp.Modules.HRM.ViewModels
{
    public class EmployeeEditViewModel
    {
        public int Id { get; set; }
        [Required, Display(Name = "Employee code")]
        public string EmployeeCode { get; set; } = string.Empty;
        [Required, Display(Name = "Full name")]
        public string FullName { get; set; } = string.Empty;
        [Required, EmailAddress]
        public string Email { get; set; } = string.Empty;
        public string? Phone { get; set; }
        [Range(1, int.MaxValue, ErrorMessage = "Choose the company."), Display(Name = "Company")]
        public int CompanyId { get; set; }
        [Range(1, int.MaxValue, ErrorMessage = "Choose the department."), Display(Name = "Department")]
        public int DepartmentId { get; set; }
        [Range(1, int.MaxValue, ErrorMessage = "Choose the designation."), Display(Name = "Designation")]
        public int DesignationId { get; set; }
        [Display(Name = "Line manager")]
        public int? EmpManagerId { get; set; }
        public EmployeeLevel Level { get; set; }
        /// <summary>Null where it was never recorded; saving leaves it as it is.</summary>
        [Display(Name = "Employee type")]
        public EmployeeType? EmployeeType { get; set; }
        [Display(Name = "Duty type")]
        public DutyType? DutyType { get; set; }
        public Gender? Gender { get; set; }
        [DataType(DataType.Date), Display(Name = "Joining date")]
        public DateTime JoiningDate { get; set; }
        [Display(Name = "Active employee")]
        public bool IsActive { get; set; }
        /// <summary>The login's roles. Used only when the person editing may manage users.</summary>
        public List<string> Roles { get; set; } = new();
    }
}
