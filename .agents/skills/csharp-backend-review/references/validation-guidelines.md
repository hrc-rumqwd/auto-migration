# Backend Validation & Architecture Guidelines

This reference covers the two-tier validation pattern, enum/constant hygiene, and avoiding hard-coded business values in C# backend code.

---

## 1. Two-Tier Validation Pattern

Never trust input data at the boundary, and never assume internal/external queries always return valid, non-null, mutable objects.

```
Incoming Request
       │
       ▼
┌───────────────────────────────────────┐
│ TIER 1: Inbound Boundary Validation  │
│ - Validate required fields            │
│ - Range, format, and boundary checks  │
│ - Reject malformed payload with 400   │
└──────────────────┬────────────────────┘
                   │
                   ▼
       Database / External API Fetch
                   │
                   ▼
┌───────────────────────────────────────┐
│ TIER 2: Post-Query Defensive Checks   │
│ - Validate entity exists (!= null)   │
│ - Verify business state/status        │
│ - Check authorization / concurrency   │
│ - Assert safe state before mutation   │
└──────────────────┬────────────────────┘
                   │
                   ▼
         Execute Mutation / Return
```

### Complete Implementation Example:

```csharp
[HttpPost("{patientId}/appointments")]
public async Task<CoreApiResponse> ScheduleAppointmentAsync(
    long patientId, 
    [FromBody] CreateAppointmentRequest request,
    CancellationToken cancellationToken)
{
    // ----------------------------------------------------
    // TIER 1: Inbound Request Validation
    // ----------------------------------------------------
    if (patientId <= 0)
    {
        return ApiResponse<object>.Fail("Invalid patient ID.");
    }

    if (request == null)
    {
        return ApiResponse<object>.Fail("Request payload cannot be empty.");
    }

    if (request.AppointmentDate < DateTime.UtcNow)
    {
        return ApiResponse<object>.Fail("Appointment date cannot be in the past.");
    }

    if (request.DoctorId <= 0)
    {
        return ApiResponse<object>.Fail("A valid doctor must be selected.");
    }

    // ----------------------------------------------------
    // TIER 2: Post-Query Defensive Validation
    // ----------------------------------------------------
    var patient = await _patientRepository.GetByIdAsync(patientId, cancellationToken);
    if (patient == null)
    {
        return ApiResponse<object>.Fail($"Patient with ID {patientId} not found.", statusCode: 404);
    }

    if (!patient.IsActive)
    {
        return ApiResponse<object>.Fail("Cannot schedule appointment for an inactive patient account.");
    }

    var doctor = await _doctorRepository.GetByIdAsync(request.DoctorId, cancellationToken);
    if (doctor == null || !doctor.IsAcceptingPatients)
    {
        return ApiResponse<object>.Fail("Selected doctor is not available for appointments.");
    }

    // Execution after passing both tiers
    var result = await _appointmentService.CreateAsync(patient, doctor, request, cancellationToken);
    return ApiResponse<object>.Ok(result, "Appointment scheduled successfully.");
}
```

---

## 2. Enums and Constants Hygiene

### Enums Placement
1. **Domain & Feature Enums:**
   - Must live in `Enums/` inside the owning module or feature folder (e.g. `Services/TonKho/Enums/StockMovementType.cs` or root `Enums/TrangThaiKhamBenh.cs`).
   - Group related statuses together. Always add clear XML doc comments to enum values describing their business meaning.

2. **File-Local Enums:**
   - Allowed outside `Enums/` **only** if private or internal to a single class and not referenced across files.

### Constants vs Dumping Grounds
- ❌ **Anti-pattern:** Dumping all strings, magic numbers, or status codes into a 2000-line `Constants.cs` or `Utils.cs` file.
- ✅ **Clean pattern:** Scope constants directly inside the class or feature that owns the concept:

```csharp
public class VoucherValidationService
{
    // Scoped directly to the concept it belongs to
    private const int MaxVoucherRedemptionsPerDay = 5;
    private const string DefaultCurrencyCode = "VND";

    // ...
}
```

---

## 3. Eliminating Hard-Coded Business Values

| Smell | Why it hurts | What to use instead |
|---|---|---|
| Hard-coded URLs / IPs (`"https://api.thirdparty.com"`) | Breaks across DEV / STAGING / PROD environments | `IOptions<ThirdPartyApiSettings>` injected from `appsettings.json` |
| Magic status numbers (`if (status == 3)`) | Unclear business intent, prone to regression | Strong enum `if (status == ShiftStatus.Closed)` |
| Hard-coded admin emails / user IDs | Fragile, leaks confidential info, untestable | Config array in `AppSettings` or DB lookup |
| Magic discount / pricing logic (`* 0.15`) | Changes frequently with business policy | Discount policy strategy or DB pricing rule |

---

## 4. Query Safety and Parameterization

Always parameterize Dapper queries. Never interpolate variables into SQL strings.

### ✅ Safe Parameterized Dapper Query:
```csharp
const string sql = @"
    SELECT ID, TENBENHNHAN, SODIENTHOAI 
    FROM BENHNHAN 
    WHERE SODIENTHOAI = :phoneNumber AND TRANGTHAI = :status";

var patient = await connection.QueryFirstOrDefaultAsync<BenhNhan>(
    sql, 
    new { phoneNumber = request.PhoneNumber, status = (int)PatientStatus.Active });
```

### ❌ Dangerous SQL Injection:
```csharp
// FORBIDDEN: Raw string interpolation in SQL
var sql = $"SELECT * FROM BENHNHAN WHERE SODIENTHOAI = '{request.PhoneNumber}'";
```
