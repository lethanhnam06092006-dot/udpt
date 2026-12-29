namespace Library.Shared.Domain;

public static class ReservationStatus
{
    public const string Pending = "Pending";
    public const string Reserved = "Reserved";
    public const string Rejected = "Rejected";
    public const string Borrowed = "Borrowed";
    public const string Returned = "Returned";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        Pending,
        Reserved,
        Rejected,
        Borrowed,
        Returned
    };

    public static bool IsValid(string? status) =>
        !string.IsNullOrWhiteSpace(status) && All.Contains(status);

    public static string Normalize(string status) =>
        status.Trim() switch
        {
            var s when s.Equals(Pending, StringComparison.OrdinalIgnoreCase) => Pending,
            var s when s.Equals(Reserved, StringComparison.OrdinalIgnoreCase) => Reserved,
            var s when s.Equals(Rejected, StringComparison.OrdinalIgnoreCase) => Rejected,
            var s when s.Equals(Borrowed, StringComparison.OrdinalIgnoreCase) => Borrowed,
            var s when s.Equals(Returned, StringComparison.OrdinalIgnoreCase) => Returned,
            _ => status.Trim()
        };
}
