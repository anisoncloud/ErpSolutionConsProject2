using Erp.Core;
using Erp.Modules.Construction.Enums;

namespace Erp.Modules.Construction.Entities
{
    public record MaterialRegisterLineInput(string? MaterialName, decimal Quantity, string? Unit, int? ProductId = null, string? Remarks = null);

    /// <summary>
    /// What a site received in one delivery: sand, bricks, stone, cement, rod, tools. Written on site, so there can be several a
    /// day. It is a record only: it moves no stock and makes no journal. The office enters the goods in Purchase &amp; Inventory
    /// from it and then marks it entered, after which it cannot change unless the mark is taken off.
    /// </summary>
    public class MaterialRegister : BaseEntity
    {
        public const int MaxLines = 100;
        private readonly List<MaterialRegisterLine> _lines = new();

        private MaterialRegister() { }

        public string Number { get; private set; } = string.Empty;
        public DateTime ReceivedDate { get; private set; }
        public int ProjectId { get; private set; }
        /// <summary>As written on site; not linked to the supplier directory.</summary>
        public string? SupplierName { get; private set; }
        public string? ChallanNo { get; private set; }
        public string? VehicleNo { get; private set; }
        public string? Notes { get; private set; }
        public MaterialRegisterStatus Status { get; private set; } = MaterialRegisterStatus.Received;
        /// <summary>The goods receipt or purchase it was entered as, as typed by the office.</summary>
        public string? EntryReference { get; private set; }
        public string? EnteredBy { get; private set; }
        public DateTime? EnteredAt { get; private set; }
        public string? CancelReason { get; private set; }
        public byte[] RowVersion { get; private set; } = Array.Empty<byte>();
        public IReadOnlyCollection<MaterialRegisterLine> Lines => _lines;

        public static MaterialRegister Create(string number, DateTime date, int projectId, string? supplier, string? challanNo, string? vehicleNo,
            string? notes, DateTime today, string? by)
        {
            if (string.IsNullOrWhiteSpace(number)) throw new ConstructionDomainException("The register number is required.");
            var register = new MaterialRegister { Number = number, CreatedBy = by };
            register.SetHeader(date, projectId, supplier, challanNo, vehicleNo, notes, today, by);
            return register;
        }

        private void RequireOpen()
        {
            if (Status == MaterialRegisterStatus.Entered)
                throw new ConstructionDomainException("This register is already entered in the system, so it cannot be changed. Ask the office to take the mark off first.");
            if (Status == MaterialRegisterStatus.Cancelled) throw new ConstructionDomainException("This register is cancelled.");
        }

        public void SetHeader(DateTime date, int projectId, string? supplier, string? challanNo, string? vehicleNo, string? notes, DateTime today, string? by)
        {
            RequireOpen();
            if (projectId <= 0) throw new ConstructionDomainException("Choose the project.");
            if (date.Year < 2000) throw new ConstructionDomainException("Enter the date received.");
            if (date.Date > today.Date) throw new ConstructionDomainException("The date cannot be in the future.");
            ReceivedDate = date.Date;
            ProjectId = projectId;
            SupplierName = Text.Optional(supplier, "The supplier", 150);
            ChallanNo = Text.Optional(challanNo, "The challan number", 50);
            VehicleNo = Text.Optional(vehicleNo, "The vehicle number", 50);
            Notes = Text.Optional(notes, "The notes", 500);
            Touch(by);
        }

        public void SetLines(IEnumerable<MaterialRegisterLineInput> lines, string? by)
        {
            RequireOpen();
            var list = lines.ToList();
            if (list.Count == 0) throw new ConstructionDomainException("Add at least one material.");
            if (list.Count > MaxLines) throw new ConstructionDomainException($"A register can have up to {MaxLines} materials.");
            var n = 0;
            var built = list.Select(l =>
            {
                var name = Text.Required(l.MaterialName, "The material on every row", 200);
                var quantity = Math.Round(l.Quantity, 3, MidpointRounding.AwayFromZero);
                if (quantity <= 0) throw new ConstructionDomainException($"Enter the quantity of {name}.");
                return new MaterialRegisterLine
                {
                    LineNo = ++n, ProductId = l.ProductId, MaterialName = name, Quantity = quantity,
                    Unit = Text.Required(l.Unit, $"The unit of {name}", 20), Remarks = Text.Optional(l.Remarks, "A remark", 300), CreatedBy = by
                };
            }).ToList();
            _lines.Clear();
            _lines.AddRange(built);
            Touch(by);
        }

        public void MarkEntered(string? reference, string? by, DateTime now)
        {
            RequireOpen();
            EntryReference = Text.Optional(reference, "The reference", 100);
            Status = MaterialRegisterStatus.Entered;
            EnteredBy = by;
            EnteredAt = now;
            Touch(by);
        }

        /// <summary>Takes the mark off, so that the register can be corrected and entered again.</summary>
        public void UndoEntered(string? by)
        {
            if (Status != MaterialRegisterStatus.Entered) throw new ConstructionDomainException("This register is not marked as entered.");
            Status = MaterialRegisterStatus.Received;
            EntryReference = null;
            EnteredBy = null;
            EnteredAt = null;
            Touch(by);
        }

        public void Cancel(string reason, string? by)
        {
            RequireOpen();
            CancelReason = Text.Reason(reason, "cancel");
            Status = MaterialRegisterStatus.Cancelled;
            Touch(by);
        }

        private void Touch(string? by) { UpdatedBy = by; UpdatedAt = DateTime.UtcNow; }
    }

    public class MaterialRegisterLine : BaseEntity
    {
        public int RegisterId { get; set; }
        public int LineNo { get; set; }
        /// <summary>The product in Purchase &amp; Inventory when the name matches one (soft link); null for anything else typed.</summary>
        public int? ProductId { get; set; }
        public string MaterialName { get; set; } = string.Empty;
        public decimal Quantity { get; set; }
        public string Unit { get; set; } = string.Empty;
        public string? Remarks { get; set; }
    }
}
