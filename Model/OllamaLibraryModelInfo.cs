namespace Ollamas_Unplugged_Personality.Model
{
    /// <summary>
    /// Represents metadata for an Ollama library model including tool-calling support,
    /// parameter sizes, and estimated download size.
    /// </summary>
    public sealed class OllamaLibraryModelInfo
    {
        /// <summary>
        /// Gets or sets the model name (and optional tag).
        /// </summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets a value indicating whether the model supports agentic function/tool calling.
        /// </summary>
        public bool SupportsTools { get; set; }

        /// <summary>
        /// Gets or sets the default (smallest standard) parameter size in billions.
        /// </summary>
        public double DefaultParametersBillions { get; set; }

        /// <summary>
        /// Gets or sets the maximum advertised parameter size in billions.
        /// </summary>
        public double MaxParametersBillions { get; set; }

        /// <summary>
        /// Gets the estimated download size in GB for the default tag (based on ~0.62 GB per billion parameters in Q4_K_M).
        /// </summary>
        public double EstimatedDefaultSizeGb =>
            DefaultParametersBillions > 0 ? Math.Round(DefaultParametersBillions * 0.62, 1) : 0;

        /// <summary>
        /// Gets the formatted display string shown in the Model Manager dropdown.
        /// </summary>
        public string DisplayText
        {
            get
            {
                string capability = SupportsTools ? "Agentic / Tools" : "Chat";
                string paramRange = MaxParametersBillions > 0
                    ? (Math.Abs(MaxParametersBillions - DefaultParametersBillions) > 0.1
                        ? $"{DefaultParametersBillions:0.#}B–{MaxParametersBillions:0.#}B"
                        : $"{MaxParametersBillions:0.#}B")
                    : string.Empty;

                string sizePart = EstimatedDefaultSizeGb > 0
                    ? $" | ~{EstimatedDefaultSizeGb:0.0} GB"
                    : string.Empty;

                string details = string.IsNullOrEmpty(paramRange)
                    ? $"{capability}{sizePart}"
                    : $"{capability} | {paramRange}{sizePart}";

                return $"{Name}  [{details}]";
            }
        }
    }

}