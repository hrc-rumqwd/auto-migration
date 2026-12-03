# Canonical Backend Naming and Casing Guidelines

This document outlines the strict naming and casing rules for the C#/.NET backend codebase.

---

## 1. Identifier Casing (`Id` vs `ID`)

All C# properties, DTO members, entities, domain aggregates, read models, and message queue items must use `Id` or `<Entity>Id` casing only.

### ✅ Allowed:
```csharp
public class BenhNhanDto
{
    public long Id { get; set; }
    public long PatientId { get; set; }
    public long ClinicShiftId { get; set; }
    public string NationalId { get; set; } = string.Empty;
}
```

### ❌ Forbidden:
```csharp
public class BenhNhanDto
{
    public long ID { get; set; }                  // ❌ Bad: uppercase ID
    public long StaffID { get; set; }             // ❌ Bad: uppercase ID
    public long AdminResourceID { get; set; }     // ❌ Bad: uppercase ID
    public string ARGID { get; set; }             // ❌ Bad: uppercase ID
}
```

### ⚠️ Legacy Database & Attribute Mapping Exception:
Uppercase `ID` is permitted **only** inside database mapping attributes, SQL projections, or ORM table column configurations where the underlying Oracle column name is uppercase:

```csharp
[Table("BENHNHAN")]
public class BenhNhan
{
    [Key]
    [Column("ID")]
    public long Id { get; set; }                  // C# property uses 'Id', column uses 'ID'

    [Column("MABACSI")]
    public string DoctorCode { get; set; } = string.Empty;
}
```

---

## 2. Member Naming Conventions

| Member Type | Convention | Example |
|---|---|---|
| Class / Struct / Record | `PascalCase` | `BenhNhanService`, `ClinicShiftResult` |
| Interface | `I` + `PascalCase` | `IBenhNhanService`, `IUnitOfWork` |
| Method | `PascalCase` | `GetActiveShiftsAsync`, `CalculateVoucherDiscount` |
| Public Property | `PascalCase` | `CreatedDate`, `IsActive`, `TotalAmount` |
| Public Constant | `PascalCase` | `public const int DefaultPageSize = 20;` |
| **Private Constant** | **`PascalCase`** | `private const int MaxRetryAttempts = 3;` |
| **Private Field** | **`_camelCase`** | `private readonly ILogger<BenhNhanService> _logger;` |
| Parameter | `camelCase` | `patientId`, `cancellationToken` |
| Local Variable | `camelCase` | `totalAmount`, `activeShiftList` |

### Code Example:
```csharp
public class ClinicShiftService : IClinicShiftService
{
    private const int MaxAllowedOverdueHours = 12; // Private const is PascalCase
    private readonly ILogger<ClinicShiftService> _logger; // Private field is _camelCase
    private readonly IClinicShiftRepository _repository;

    public ClinicShiftService(
        ILogger<ClinicShiftService> logger, 
        IClinicShiftRepository repository)
    {
        _logger = logger;
        _repository = repository;
    }

    public async Task<CoreApiResponse> CloseExpiredShiftsAsync(
        long branchId, 
        CancellationToken cancellationToken = default)
    {
        var cutoffTime = DateTime.UtcNow.AddHours(-MaxAllowedOverdueHours);
        var expiredShifts = await _repository.GetShiftsOlderThanAsync(branchId, cutoffTime, cancellationToken);
        // ...
    }
}
```

---

## 3. Vietnamese Domain Terms vs Infrastructure Terms

The backend is built for Vietnamese healthcare operations. Follow this strict terminology divide:

1. **Domain Entities and Clinical Terms:**
   - Keep intentional Vietnamese names: `BenhNhan`, `ThuocVatTu`, `TonKho`, `PhieuThu`, `TiemChung`, `CaKham`, `KhoaPhong`.
   - Do **not** translate these to generic English equivalents (`Patient`, `Medicine`, `Inventory`, etc.) because they mirror Oracle schemas, stored procedures, and clinical regulatory terminology.

2. **Infrastructure and Architectural Patterns:**
   - Always use standard English: `Service`, `Repository`, `Controller`, `Factory`, `Handler`, `Request`, `Response`, `Job`, `Middleware`.
   - Combined example: `BenhNhanService`, `IBenhNhanRepository`, `TonKhoController`.

---

## 4. Test Class and Method Naming

Unit test methods must strictly reflect the unit of work, scenario, and expected outcome.

### Pattern:
```
<UnitOfWork/Method>_<StateUnderTest>_<ExpectedBehavior>
```

### Examples:
- `CalculateDiscount_WhenVoucherIsExpired_ThrowsInvalidOperationException()`
- `GetPatientById_WhenIdDoesNotExist_ReturnsNull()`
- `AutoDongCa_WhenActiveShiftsExist_ClosesAllAndSendsNotification()`
- `CreatePrescription_WithValidMedicines_PersistsSuccessfully()`
