/// <summary>
/// Represents metadata for an Ollama library model including tool-calling support and parameter size.
/// </summary>
public sealed class OllamaLibraryModelInfo
{
    public string Name { get; set; } = string.Empty;
    public bool SupportsTools { get; set; }
    public double MaxParametersBillions { get; set; }

    /// <summary>
    /// Formatted display string shown in the Model Manager dropdown.
    /// </summary>
    public string DisplayText
    {
        get
        {
            string capability = SupportsTools ? "Agentic / Tools" : "Chat";
            string size = MaxParametersBillions > 0
                    ? $" | up to {MaxParametersBillions:0.#}B"
                    : string.Empty;
            return $"{Name}  [{capability}{size}]";
        }
    }
}
