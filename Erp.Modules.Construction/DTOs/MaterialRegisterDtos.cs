using Erp.Core.Contracts.Construction;
using Erp.Modules.Construction.Enums;

namespace Erp.Modules.Construction.DTOs
{
    public class MaterialRegisterFilter
    {
        public int? ProjectId { get; set; }
        public MaterialRegisterStatus? Status { get; set; }
        public DateTime? From { get; set; }
        public DateTime? To { get; set; }
        /// <summary>Number, material, supplier, challan or vehicle.</summary>
        public string? Term { get; set; }
    }

    public class MaterialRegisterLineDto
    {
        public string? MaterialName { get; set; }
        public decimal Quantity { get; set; }
        public string? Unit { get; set; }
        public string? Remarks { get; set; }
    }

    public class MaterialRegisterEditDto
    {
        public int Id { get; set; }
        public string? Number { get; set; }
        public DateTime ReceivedDate { get; set; } = DateTime.Today;
        public int ProjectId { get; set; }
        public string? SupplierName { get; set; }
        public string? ChallanNo { get; set; }
        public string? VehicleNo { get; set; }
        public string? Notes { get; set; }
        public List<MaterialRegisterLineDto> Lines { get; set; } = new();
    }

    public class MaterialRegisterDetailsDto : MaterialRegisterEditDto
    {
        public string ProjectLabel { get; set; } = string.Empty;
        public MaterialRegisterStatus Status { get; set; }
        public string? CreatedBy { get; set; }
        public DateTime CreatedAt { get; set; }
        public string? EntryReference { get; set; }
        public string? EnteredBy { get; set; }
        public DateTime? EnteredAt { get; set; }
        public string? CancelReason { get; set; }
    }

    public class MaterialRegisterListItemDto
    {
        public int Id { get; set; }
        public string Number { get; set; } = string.Empty;
        public DateTime ReceivedDate { get; set; }
        public string ProjectLabel { get; set; } = string.Empty;
        public string? SupplierName { get; set; }
        public string? ChallanNo { get; set; }
        public string? VehicleNo { get; set; }
        public MaterialRegisterStatus Status { get; set; }
        public string? EntryReference { get; set; }
        public List<MaterialRegisterLineDto> Lines { get; set; } = new();
    }

    /// <summary>One material on one register.</summary>
    public class MaterialReceivedRowDto
    {
        public int RegisterId { get; set; }
        public string Number { get; set; } = string.Empty;
        public DateTime ReceivedDate { get; set; }
        public string ProjectLabel { get; set; } = string.Empty;
        public string? SupplierName { get; set; }
        public string? ChallanNo { get; set; }
        public MaterialRegisterStatus Status { get; set; }
        public string MaterialName { get; set; } = string.Empty;
        public decimal Quantity { get; set; }
        public string Unit { get; set; } = string.Empty;
        public string? Remarks { get; set; }
    }

    /// <summary><see cref="NotEntered"/>: the part of <see cref="Quantity"/> the office has not entered in the system yet.</summary>
    public record MaterialReceivedTotalDto(string MaterialName, string Unit, decimal Quantity, decimal NotEntered, int Deliveries);

    /// <summary>Received materials date by date, and the total of each material and unit. Cancelled registers count only when asked for.</summary>
    public class MaterialReceivedDto
    {
        public List<MaterialReceivedRowDto> Rows { get; set; } = new();
        public List<MaterialReceivedTotalDto> Totals { get; set; } = new();
    }

    /// <summary>Products to pick from: name and stock unit only, no prices.</summary>
    public record MaterialOption(string Name, string Unit);

    public class MaterialRegisterFormOptions
    {
        public IReadOnlyList<ProjectLookupDto> Projects { get; set; } = Array.Empty<ProjectLookupDto>();
        public IReadOnlyList<MaterialOption> Materials { get; set; } = Array.Empty<MaterialOption>();
    }
}
