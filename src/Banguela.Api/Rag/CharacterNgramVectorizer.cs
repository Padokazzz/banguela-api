using System.Text;

namespace Banguela.Api.Rag;

public static class CharacterNgramVectorizer
{
    public static IReadOnlyDictionary<uint, float> Create(string text)
    {
        var normalized = QuestionAnalyzer.Normalize(text);
        var features = new Dictionary<uint, float>();
        foreach (var word in normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            AddFeature(features, $"w:{word}", 1f);

            var padded = $"^{word}$";
            for (var size = 2; size <= 4; size++)
            {
                for (var start = 0; start <= padded.Length - size; start++)
                {
                    AddFeature(features, $"c:{padded.Substring(start, size)}", 0.5f);
                }
            }
        }

        return features;
    }

    public static float CosineSimilarity(
        IReadOnlyDictionary<uint, float> left,
        IReadOnlyDictionary<uint, float> right)
    {
        if (left.Count == 0 || right.Count == 0)
        {
            return 0;
        }

        var dot = 0f;
        var leftNorm = 0f;
        var rightNorm = 0f;

        foreach (var (key, value) in left)
        {
            leftNorm += value * value;
            if (right.TryGetValue(key, out var rightValue))
            {
                dot += value * rightValue;
            }
        }

        foreach (var value in right.Values)
        {
            rightNorm += value * value;
        }

        return leftNorm == 0 || rightNorm == 0
            ? 0
            : dot / MathF.Sqrt(leftNorm * rightNorm);
    }

    private static void AddFeature(IDictionary<uint, float> features, string feature, float weight)
    {
        var hash = 2166136261u;
        foreach (var character in Encoding.UTF8.GetBytes(feature))
        {
            hash = (hash ^ character) * 16777619u;
        }

        features.TryGetValue(hash, out var current);
        features[hash] = current + weight;
    }
}
