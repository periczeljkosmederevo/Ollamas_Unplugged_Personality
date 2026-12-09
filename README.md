# Ollamas_Unplugged_Personality

**Ollama Unplugged with Personality** is a C# application that transforms traditional AI interactions by injecting personality and customization into the chatbot experience. From sarcastic critics to inquisitive experts, this app allows you to craft an AI persona that’s as dynamic as you want it to be!

## Features

- **Dynamic AI Personalities**: Customize the AI's tone, personality, and politeness.
- **Context-Aware Responses**: AI evolves its responses based on past interactions.
- **Model Configuration**: Save and load multiple personality profiles for easy switching.
- **Fact-Checking Support**: Enable or disable factual accuracy in responses.
- **Customizable Fields**:
  - Personality, Tone, and Politeness Level
  - Field of Expertise and Role
  - Language and Creativity Level

## Getting Started

### Prerequisites

Ensure you have the following installed:

- **.NET Core SDK (8.0 or higher)**: [Download here](https://dotnet.microsoft.com/download)
- **Visual Studio**: [Download Visual Studio](https://visualstudio.microsoft.com/)
- **Ollama AI API**:
  - Download and install from the [Ollama website](https://ollama.com).
  - Run the API locally with `ollama start`.
  - Install at least one AI model using `ollama pull <model_name>`.

### Installation

1. Clone the repository:
   ```bash
   git clone https://github.com/your-username/ollama-unplugged.git
   cd ollama-unplugged
   ```
2. Start the local Ollama service:
   ```bash
   ollama serve
   ```
3. Pull at least one model:
   ```bash
   ollama pull qwen4:latest
   ```
4. Set the API endpoint (default `http://localhost:11434`) in `appsettings.json` / environment config.
5. Build: **Build → Rebuild Solution**, then run.


## Usage

1. Create a personality profile (or load a saved one).
2. Set the desired fields: Personality, Tone, Politeness, Expertise, Role, Language, Creativity, Fact-checking.
3. Select the model and start chatting.
4. Save the profile to switch back to it later.

## License

This project is licensed under the **CC0-1.0** license (Public Domain). 
To the extent possible under law, the author(s) have dedicated all copyright and related rights to this software to the public domain worldwide.

## Support

- **Name:** Željko Perić
- **Email:** periczeljkosmederevo@yahoo.com

---