using Erp.Core.Identity;
using Erp.Core.Interfaces;
using Erp.Modules.HRM.DTOs;
using Erp.Modules.HRM.Entities;
using Erp.Modules.HRM.Repositories;
using Microsoft.AspNetCore.Identity;
using System;
using System.Collections.Generic;
using System.Text;

namespace Erp.Modules.HRM.Services
{
    public class EmployeeService : IEmployeeService
    {
        
        //private readonly UserManager<ApplicationUser> _userManager;
        private readonly IHrmUnitOfWork _uow;

        public EmployeeService(IHrmUnitOfWork uow)
        {            
            _uow = uow;
        }

        public async Task<(bool Success, string? Error, Guid EmployeeId)> CreateEmployeeAsync(EmployeeCreateDto dto)
        {
            if (await _uow.Employees.EmployeeCodeExistsAsync(dto.EmployeeCode))
            {
                return (false, "Employee code is already exists", Guid.Empty);
            }
            if (await _uow.Departments.GetDepartmentByIdAsync(dto.DepartmentId)==null)
            {
                return (false, "Selected department does not exist.", Guid.Empty);
            }
            if (await _uow.Designations.GetByIdAsync(dto.DesignationId) == null)
            {
                return (false, "Selected designation does not exist.", Guid.Empty);
            }
            if (dto.EmpManagerId.HasValue && !await _uow.Employees.ExistsActiveAsync(dto.EmpManagerId.Value))
            {
                return (false, "Selected manager does not exist or is inactive.", Guid.Empty);
            }
            var employee = new Employee
            {
                UserId = dto.UserId,
                EmployeeCode = dto.EmployeeCode,
                FullName = dto.FullName,
                Email = dto.Email,
                Phone = dto.Phone,
                DepartmentId = dto.DepartmentId,
                DesignationId = dto.DesignationId,
                CompanyId = dto.CompanyId,
                Level = dto.Level,
                JoiningDate = dto.JoiningDate,
                IsActive = true,
                CreatedAt = DateTime.UtcNow,
                EmpManagerId = dto.EmpManagerId
            };
            // Single-repo write — plain SaveChangesAsync is enough here.
            // (Multi-repo/cross-module orchestration happens one level up, in the controller —
            // see Section 6, where this call gets wrapped in ExecuteInTransactionAsync alongside
            // the Identity user creation.)
            await _uow.Employees.AddAsync(employee);
            await _uow.SaveChangesAsync();
            return (true, null, employee.PublicId);
        }

        public Task<List<Employee>> GetActiveByDepartmentAsync(int departmentId) =>
    _uow.Employees.GetActiveByDepartmentAsync(departmentId);

        public Task<(bool Success, string? Error)> DeactivateAsync(Guid id)
        {
            throw new NotImplementedException();
        }

        public Task<IReadOnlyList<EmployeeDto>> GetAllAsync()
        {
            throw new NotImplementedException();
        }

        public Task<EmployeeDto?> GetByIdAsync(Guid id)
        {
            throw new NotImplementedException();
        }

        public Task<EmployeeDto?> GetByUserIdAsync(Guid userId)
        {
            throw new NotImplementedException();
        }

        public Task<bool> IsOwnerAsync(Guid employeeId, Guid userId)
        {
            throw new NotImplementedException();
        }

        public async Task<(bool Success, string? Error)> UpdateEmployeeAsync(EmployeeUpdateDto dto)
        {
            var employee = await _uow.Employees.FirstOrDefaultAsync(e => e.Id == dto.Id && !e.IsDeleted);
            if (employee is null) return (false, "The employee was not found.");

            var code = dto.EmployeeCode.Trim();
            if (await _uow.Employees.ExistsAsync(e => e.EmployeeCode == code && e.Id != dto.Id))
                return (false, "Employee code already exists.");
            if (!await _uow.Companies.ExistsAsync(c => c.Id == dto.CompanyId)) return (false, "Selected company does not exist.");
            if (!await _uow.Departments.ExistsAsync(d => d.Id == dto.DepartmentId)) return (false, "Selected department does not exist.");
            if (!await _uow.Designations.ExistsAsync(d => d.Id == dto.DesignationId)) return (false, "Selected designation does not exist.");

            // A department's head must be an active member of it.
            if ((dto.DepartmentId != employee.DepartmentId || (!dto.IsActive && employee.IsActive))
                && await _uow.Departments.FirstOrDefaultAsync(d => d.HeadEmployeeId == dto.Id && !d.IsDeleted) is { } headed)
                return (false, $"{employee.FullName} is the head of {headed.Name}. Choose another head for it first.");

            if (dto.EmpManagerId is int managerId && managerId != employee.EmpManagerId)
            {
                if (managerId == dto.Id) return (false, "An employee cannot be their own manager.");
                if (!await _uow.Employees.ExistsActiveAsync(managerId)) return (false, "Selected manager does not exist or is inactive.");
                // Up the line from the new manager: meeting this employee would make a circle.
                var seen = new HashSet<int>();
                for (int? above = managerId; above is int id && seen.Add(id);)
                {
                    above = (await _uow.Employees.GetRefAsync(id))?.ManagerId;
                    if (above == dto.Id) return (false, "The selected manager reports to this employee.");
                }
            }

            employee.EmployeeCode = code;
            employee.FullName = dto.FullName.Trim();
            employee.Email = dto.Email.Trim();
            employee.Phone = dto.Phone;
            employee.CompanyId = dto.CompanyId;
            employee.DepartmentId = dto.DepartmentId;
            employee.DesignationId = dto.DesignationId;
            employee.EmpManagerId = dto.EmpManagerId;
            employee.Level = dto.Level;
            employee.EmployeeType = dto.EmployeeType ?? employee.EmployeeType;
            employee.DutyType = dto.DutyType ?? employee.DutyType;
            employee.Gender = dto.Gender ?? employee.Gender;
            employee.JoiningDate = dto.JoiningDate;
            employee.IsActive = dto.IsActive;
            employee.UpdatedBy = dto.UpdatedBy;
            employee.UpdatedAt = DateTime.UtcNow;
            await _uow.SaveChangesAsync();
            return (true, null);
        }
        
    }
}
