namespace AwA.RamMap;

internal static class SearchCursor
{
    public static int Move(int current, int count, int direction)
    {
        if (count <= 0 || direction is not (-1 or 1)) return -1;
        if (current < 0 || current >= count) return direction > 0 ? 0 : count - 1;
        return (int)(((long)current + direction + count) % count);
    }
}
