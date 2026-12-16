# Ollamas_Unplugged_Personality

**Ollama Unplugged with Personality** is a C# Windows Forms application that transforms traditional local AI interactions by injecting customizable personas and autonomous, sandboxed file-system agent capabilities into the chatbot experience. From sarcastic critics to inquisitive coding experts, this app lets you craft a dynamic AI persona that can also inspect, document, and modify files inside a chosen workspace folder.

## Features

* **Dynamic AI Personalities**: Customize the AI's tone, personality, and politeness.
* **Autonomous Local File Agent (Workspace)**:
  * **Sandboxed Directory Access**: Grant the model controlled access to a single selected workspace directory with strict path-traversal protection (`ResolveSafePath`).
  * **Multi-Step Tool Execution**: Supports native Ollama tool calling (`/api/chat`) for `list_directory`, `read_file`, `write_file`, `create_directory`, and `delete_file`.
  * **Security Confirmation Prompts**: Displays a thread-safe confirmation dialog with a content preview before creating, overwriting, or deleting any file on disk.
  * **Real-Time Agent Status**: Live status updates showing active tool execution, target folders, and user approval/denial feedback.
* **Thinking-Model Support**: Automatically parses and strips `<think>` / `<thought>` reasoning blocks from thinking-capable local models (such as `qwen4`).
* **Context-Aware Responses**: Evolves tone and response length dynamically based on conversation history.
* **Model Configuration**: Save and load multiple personality and workspace profiles (`.configuration` files) for instant switching.
* **Fact-Checking Support**: Enable or disable strict factual accuracy instructions in responses.
* **Customizable Fields**:
  * Personality, Tone, Politeness Level, and Conversation Style
  * Field of Expertise and Role
  * Language, Detail Level, Response Length, and Creativity Level
  * File System Access toggle and Allowed Workspace Folder path

## Getting Started

### Prerequisites

Ensure you have the following installed:

* **.NET 10 SDK (`net10.0-windows`)**: [Download here](https://dotnet.microsoft.com/download)
* **Visual Studio 2022 / 2026** (with the *.NET desktop development* workload): [Download Visual Studio](https://visualstudio.microsoft.com/)
* **Ollama**:
  * Download and install from the [Ollama website](https://ollama.com).
  * Run the local service with `ollama serve`.
  * Pull a tool-capable AI model using `ollama pull <model_name>` (e.g., `ollama pull qwen4:latest`).

### Installation

1. Clone the repository:

   ```bash
   git clone https://github.com/periczeljkosmederevo/Ollamas_Unplugged_Personality.git
   cd Ollamas_Unplugged_Personality
   ```
2. Start the local Ollama service:

   ```bash
   ollama serve
   ```
3. Pull a model that supports tool calling (recommended: `qwen4:latest`):

   ```bash
   ollama pull qwen4:latest
   ```
4. Open the solution in Visual Studio, run **Build → Rebuild Solution**, and launch the application (connects to `http://localhost:11434` by default).

## Usage

1. Create a personality profile (or load a saved one from the **Configurations** dropdown).
2. Set the desired fields: Personality, Tone, Politeness, Expertise, Role, Language, Detail Level, Response Length, Creativity, and Fact-Checking.
3. Select an Ollama model and start chatting.
4. *(Optional)* Enable **File System Access**, click **Browse...** to select a target workspace folder, and ask the model to list, read, document, or update files in that folder—approving or denying each write/delete operation via the security confirmation prompt.
5. Click **Save** to persist the profile (including workspace settings) for future sessions.

## License

This project is licensed under the **CC0-1.0** license (Public Domain). To the extent possible under law, the author(s) have dedicated all copyright and related rights to this software to the public domain worldwide.

## Support

* **Name:** Željko Perić
* **Email:** periczeljkosmederevo@yahoo.com

---