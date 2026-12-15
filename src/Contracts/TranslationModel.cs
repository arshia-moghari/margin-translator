namespace Margin.Contracts;

public enum ApiProvider { Gemini, OpenAI, Azure, DeepL, Ollama }

public sealed record TranslationModel
{
    private TranslationModel(string id, string name, ApiProvider provider, bool freeTier, bool recommended, string useCase, string description)
        => (Id, Name, Provider, FreeTier, Recommended, UseCase, Description) = (id, name, provider, freeTier, recommended, useCase, description);

    public string Id { get; }
    public string Name { get; }
    public ApiProvider Provider { get; }
    public bool FreeTier { get; }
    public bool Recommended { get; }
    public string UseCase { get; }
    public string? DownloadSize => Id switch
    {
        "translategemma:4b" => "3.3 GB",
        "qwen3:0.6b" => "523 MB",
        "qwen3.5:9b" => "6.6 GB",
        _ => null
    };
    public string MenuPurpose => (Recommended ? $"Recommended for {UseCase}." : $"For {UseCase}.")
        + (DownloadSize is string size ? $" · {size}" : "");
    public string MenuHeading => $"{Name} · {(Provider == ApiProvider.Ollama ? "On device" : FreeTier ? "Free tier" : "Paid")}";
    public string MenuName => $"{MenuHeading}. {MenuPurpose}";
    public bool UsesResponses => Provider == ApiProvider.OpenAI && Id != "gpt-5.5";
    public string Description { get; }
    public override string ToString() => Recommended ? $"{MenuHeading} · Recommended" : MenuHeading;

    public static TranslationModel Local { get; } = new("translategemma:4b", "TranslateGemma 4B", ApiProvider.Ollama, true, false,
        "everyday offline reading", "A translation specialist for everyday reading.");
    public static TranslationModel Compact { get; } = new("qwen3:0.6b", "Qwen3 0.6B", ApiProvider.Ollama, true, false,
        "short, simple text", "Smallest download. Complex passages and names may be less accurate.");
    public static TranslationModel Qwen { get; } = new("qwen3.5:9b", "Qwen3.5 9B", ApiProvider.Ollama, true, false,
        "nuanced passages offline", "A larger general-purpose model. Requires more memory and can be slower.");

    public static TranslationModel Terra { get; } = new("gpt-6.1-terra", "GPT-6.1 Terra", ApiProvider.OpenAI, false, true,
        "live reading with low delay", "Recommended for live reading. Fastest in our three-sentence Swedish-to-English check, preserving names, numbers and family relationships.");
    public static TranslationModel Sol { get; } = new("gpt-6.2-sol", "GPT-6.2 Sol", ApiProvider.OpenAI, false, false,
        "balancing quality and cost", "Balances capability and cost for everyday passages. Uses low reasoning effort.");
    public static TranslationModel Astra { get; } = new("gpt-6.2-astra", "GPT-6.2 Astra", ApiProvider.OpenAI, false, false,
        "demanding passages", "OpenAI’s most capable model for demanding passages. Uses low reasoning effort.");
    public static TranslationModel Luna { get; } = new("gpt-6-luna", "GPT-6 Luna", ApiProvider.OpenAI, false, false,
        "low-cost everyday translation", "Low-cost OpenAI option for frequent, straightforward translations.");

    public static TranslationModel Hydrogen { get; } = new("gemini-4-hydrogen", "Gemini 4 Hydrogen",
        ApiProvider.Gemini, true, true, "live reading on the free tier", "Recommended for live reading on a free project.");
    public static TranslationModel Flash { get; } = new("gemini-3.6-flash", "Gemini 3.6 Flash",
        ApiProvider.Gemini, true, false, "rapid screen updates", "A low-latency option for frequent screen updates.");
    public static TranslationModel FlashLite { get; } = new("gemini-3.1-flash-lite", "Gemini 3.1 Flash-Lite",
        ApiProvider.Gemini, true, false, "frequent short passages", "A lightweight Gemini model for frequent translations with surrounding context.");
    public static TranslationModel Azure { get; } = new("azure-translator", "Azure Translator · Fast",
        ApiProvider.Azure, true, true, "quick sentence translation", "Standard text translation in short groups of sentences. Use a Translator resource key.");
    public static TranslationModel DeepL { get; } = new("deepl", "DeepL Translator",
        ApiProvider.DeepL, true, false, "sentences with surrounding context", "Translates complete sentences with nearby text as context. Use a DeepL API Free or Pro key.");

    // Translation evidence first (WMT26), then provider guidance for live reading.
    public static IReadOnlyList<TranslationModel> Ranked { get; } = Array.AsReadOnly<TranslationModel>([
        new("gemini-3.1-pro-preview", "Gemini 3.1 Pro Preview", ApiProvider.Gemini, false, true,
            "translation quality", "Recommended for translation quality. In the top group for 15 of 23 WMT26 language pairs."),
        Terra, Sol, Astra, Luna,
        new("gpt-5.5", "GPT-5.5", ApiProvider.OpenAI, false, false, "general text translation", "A paid OpenAI option evaluated in the WMT26 human translation study."),
        new("gemini-4-neon", "Gemini 4 Neon", ApiProvider.Gemini, false, false, "complex passages with quick responses", "A paid Gemini option for complex passages and fast responses."),
        Local, Compact, Qwen, Hydrogen, Flash, FlashLite, Azure, DeepL
    ]);
}
