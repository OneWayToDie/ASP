namespace AcademyAgain.Components.Shared
{
    public sealed record ListSort<T>(string Title, Func<T, object?> Key);
}
