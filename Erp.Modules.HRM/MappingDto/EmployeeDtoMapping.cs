using Erp.Modules.HRM.DTOs;
using Erp.Modules.HRM.Entities;
using Erp.Modules.HRM.ViewModels;
using System;
using System.Collections.Generic;
using System.Text;

namespace Erp.Modules.HRM.MappingDto
{
    public static class EmployeeDtoMapping
    {
        public static EmployeeDto ToDto(this Employee model)
        {
            return new()
            {
                Id = model.Id,
                FullName = model.FullName,
                EmployeeCode = model.EmployeeCode,
                Email = model.Email,
                Phone = model.Phone
            };
        }


        public static List<EmployeeDto> ToListDto(this IEnumerable<Employee> model)
        {
            return model.Select(x => x.ToDto()).ToList();
        }

        public static EmployeeEditViewModel ToEditViewModel(this Employee e) => new()
        {
            Id = e.Id, EmployeeCode = e.EmployeeCode, FullName = e.FullName, Email = e.Email, Phone = e.Phone, CompanyId = e.CompanyId,
            DepartmentId = e.DepartmentId, DesignationId = e.DesignationId, EmpManagerId = e.EmpManagerId, Level = e.Level,
            // 0 in the database means it was never recorded.
            EmployeeType = Enum.IsDefined(e.EmployeeType) ? e.EmployeeType : null, DutyType = Enum.IsDefined(e.DutyType) ? e.DutyType : null,
            Gender = Enum.IsDefined(e.Gender) ? e.Gender : null, JoiningDate = e.JoiningDate, IsActive = e.IsActive
        };

        public static EmployeeUpdateDto ToUpdateDto(this EmployeeEditViewModel m, string? updatedBy) => new()
        {
            Id = m.Id, EmployeeCode = m.EmployeeCode, FullName = m.FullName, Email = m.Email, Phone = m.Phone, CompanyId = m.CompanyId,
            DepartmentId = m.DepartmentId, DesignationId = m.DesignationId, EmpManagerId = m.EmpManagerId, Level = m.Level,
            EmployeeType = m.EmployeeType, DutyType = m.DutyType, Gender = m.Gender, JoiningDate = m.JoiningDate, IsActive = m.IsActive,
            UpdatedBy = updatedBy
        };
        public static EmployeeCreateDto ToCreateDto(this EmployeeFormViewModel empvm)
        {
            return new()
            {
                UserId = empvm.UserId,
                EmployeeCode = empvm.EmployeeCode,
                FullName = empvm.FullName,
                Email = empvm.Email,
                Phone = empvm.Phone,
                DepartmentId = empvm.DepartmentId,
                DesignationId = empvm.DesignationId,
                CompanyId = empvm.CompanyId,
                Level = empvm.Level,
                JoiningDate = empvm.JoiningDate,
                Salary = empvm.Salary,
                IsActive = true,
                CreatedAt = DateTime.UtcNow,
                EmpManagerId = empvm.EmpManagerId
            };
        }
    }
}
