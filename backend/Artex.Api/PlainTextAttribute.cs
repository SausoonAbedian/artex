using System.ComponentModel.DataAnnotations;

// PostgreSQL cannot store the NUL character: without this check it would end as a server error.
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Parameter)]
public class PlainTextAttribute() : ValidationAttribute("{0} must not be blank or hold a NUL character.")
{
    public bool AllowBlank { get; set; }

    public override bool IsValid(object? value) =>
        value is not string text || (!text.Contains('\0') && (AllowBlank || !string.IsNullOrWhiteSpace(text)));
}
