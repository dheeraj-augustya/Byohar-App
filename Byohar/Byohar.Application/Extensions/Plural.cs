namespace Byohar.Application.Extensions;

/// <summary>"1 family" but "26 families", in every book and card. Hindi passes both forms too ("परिवार", "परिवार").</summary>
public static class Plural
{
    public static string Word(int count, string one, string many) => count == 1 ? one : many;

    /// <summary>"26 families": number and word, as inside a sentence.</summary>
    public static string Count(int count, string one, string many) => $"{count} {Word(count, one, many).ToLowerInvariant()}";
}
