using System.ComponentModel.DataAnnotations;

namespace Usterki.Admin.Services;

public sealed class MemberFiltersForm
{
    [RegularExpression("^(Owner|Manager|Resident|Technician)$")]
    public string? Role { get; set; }

    public bool? IsActive { get; set; }
}

public sealed class AddManagerForm
{
    [Required(ErrorMessage = "Podaj adres e-mail."), EmailAddress,
     StringLength(256)]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "Podaj powód dodania zarządcy."),
     StringLength(1000, MinimumLength = 3)]
    public string Reason { get; set; } = string.Empty;
}

public sealed class AddTechnicianForm
{
    [Required(ErrorMessage = "Podaj adres e-mail."), EmailAddress,
     StringLength(256)]
    public string Email { get; set; } = string.Empty;
}

public sealed class MemberAccessForm
{
    [Required(ErrorMessage = "Podaj powód zmiany dostępu."),
     StringLength(1000, MinimumLength = 3)]
    public string Reason { get; set; } = string.Empty;
}
