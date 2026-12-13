namespace Inventory.Core;

/// <summary>Sortiert Portnamen natürlich: 2 vor 10, 1/0/9 vor 1/0/10, GigabitEthernet1/0/2 vor GigabitEthernet1/0/12.</summary>
public sealed class PortNameComparer : IComparer<string>
{
    public static PortNameComparer Instance { get; } = new();

    public int Compare(string? x, string? y)
    {
        x ??= "";
        y ??= "";
        int i = 0, j = 0;
        while (i < x.Length && j < y.Length)
        {
            if (char.IsAsciiDigit(x[i]) && char.IsAsciiDigit(y[j]))
            {
                var startX = i;
                var startY = j;
                while (i < x.Length && char.IsAsciiDigit(x[i]))
                    i++;
                while (j < y.Length && char.IsAsciiDigit(y[j]))
                    j++;
                var a = x[startX..i].TrimStart('0');
                var b = y[startY..j].TrimStart('0');
                var order = a.Length != b.Length ? a.Length.CompareTo(b.Length) : string.CompareOrdinal(a, b);
                if (order != 0)
                    return order;
            }
            else
            {
                var order = char.ToUpperInvariant(x[i]).CompareTo(char.ToUpperInvariant(y[j]));
                if (order != 0)
                    return order;
                i++;
                j++;
            }
        }
        return (x.Length - i).CompareTo(y.Length - j);
    }
}
