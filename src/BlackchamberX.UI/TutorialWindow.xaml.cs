using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace BlackchamberX.UI;

public partial class TutorialWindow : Window
{
    private static readonly string[] TopicKeys =
    {
        "dashboard", "agents", "testing", "models", "knowledge", "code", "inbox", "audit", "api"
    };

    private int _currentIndex = 0;

    /// <summary>Creates the tutorial window.</summary>
    /// <remarks>How it works: Loads the XAML and starts loading its data. Purpose: Desktop screen.</remarks>
    public TutorialWindow(string? initialTopic = null)
    {
        InitializeComponent();
        if (!string.IsNullOrEmpty(initialTopic))
        {
            var idx = Array.IndexOf(TopicKeys, initialTopic.ToLowerInvariant());
            if (idx >= 0) _currentIndex = idx;
        }
        LoadTopic(_currentIndex);
    }

    /// <summary>Opens the clicked topic.</summary>
    /// <remarks>How it works: Reads the topic key from the button. Purpose: Tutorial navigation.</remarks>
    private void TopicButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string tag)
        {
            var idx = Array.IndexOf(TopicKeys, tag.ToLowerInvariant());
            if (idx >= 0) LoadTopic(idx);
        }
    }

    /// <summary>Shows the previous topic.</summary>
    /// <remarks>How it works: LoadTopic(index - 1). Purpose: Tutorial navigation.</remarks>
    private void BtnPrevTopic_Click(object sender, RoutedEventArgs e)
    {
        if (_currentIndex > 0) LoadTopic(_currentIndex - 1);
    }

    /// <summary>Shows the next topic.</summary>
    /// <remarks>How it works: LoadTopic(index + 1). Purpose: Tutorial navigation.</remarks>
    private void BtnNextTopic_Click(object sender, RoutedEventArgs e)
    {
        if (_currentIndex < TopicKeys.Length - 1) LoadTopic(_currentIndex + 1);
    }

    /// <summary>Closes the tutorial.</summary>
    /// <remarks>How it works: Close(). Purpose: Close button.</remarks>
    private void BtnClose_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    /// <summary>Shows one tutorial topic.</summary>
    /// <remarks>How it works: Fills the title and steps for the topic. Purpose: Built-in help.</remarks>
    public void LoadTopic(int index)
    {
        _currentIndex = Math.Clamp(index, 0, TopicKeys.Length - 1);
        BtnPrevTopic.IsEnabled = _currentIndex > 0;
        BtnNextTopic.IsEnabled = _currentIndex < TopicKeys.Length - 1;

        // Reset button colors
        var buttons = new[]
        {
            BtnTopicDashboard, BtnTopicAgents, BtnTopicTesting, BtnTopicModels, BtnTopicKnowledge,
            BtnTopicCode, BtnTopicInbox, BtnTopicAudit, BtnTopicApi
        };

        for (int i = 0; i < buttons.Length; i++)
        {
            if (i == _currentIndex)
            {
                buttons[i].Background = (Brush)FindResource("PrimaryBlue");
                buttons[i].Foreground = (Brush)FindResource("TextLight");
            }
            else
            {
                buttons[i].Background = (Brush)FindResource("BorderColor");
                buttons[i].Foreground = (Brush)FindResource("TextLight");
            }
        }

        switch (TopicKeys[_currentIndex])
        {
            case "dashboard":
                TxtGuideBadge.Text = "SYSTEM DASHBOARD";
                TxtGuideTitle.Text = "🏠 Security Operations & System Health Dashboard";
                TxtGuideSubtitle.Text = "High-level operational overview, Mandatory Access Control clearance, and quick system links.";
                TxtPurpose.Text = "The Dashboard is the central mission control interface. It immediately displays your active security clearance, system integrity state, registered agent counts, and storage metrics so you always know your operational authority before querying or configuring bots.";
                TxtSteps.Text = "1. Check your account and clearance in the top banner.\n2. The four cards show live numbers from the Studio: agents you can use, registered models, knowledge collections at your clearance, and the audit chain check (administrators).\n3. Use the quick buttons to jump to Agent Chat, Models, Knowledge or the Audit log.";
                TxtControls.Text = "• Quick Action 'Chat with an Agent': Navigates directly to the governed conversation view.\n• Quick Action 'Train New Model': Opens the from-scratch pure C# GPT trainer.\n• Quick Action 'Knowledge Collections': Opens document and audio transcription manager.\n• Clearance Badge (Top Header): Indicates the current user's Bell-LaPadula clearance ceiling.";
                TxtExampleOutput.Text = "Example:\n- Agents: 3 agents (2 published and active)\n- Models: 2 models (2 validated)\n- Knowledge: 4 collections\n- Audit: Chain intact, 1,204 events checked";
                TxtSecurityNotes.Text = "Rule: Guests or unauthenticated operators are constrained strictly to Unclassified public agents. You cannot read up to documents higher than your active session clearance.";
                break;

            case "agents":
                TxtGuideBadge.Text = "GOVERNED AGENT CHAT";
                TxtGuideTitle.Text = "🤖 Governed AI Agent & Threat Simulation Console";
                TxtGuideSubtitle.Text = "Interact with scope-locked bots, inspect real-time grounding scores, view citations, and run red-team tests.";
                TxtPurpose.Text = "Provides a secure conversation interface where agents are programmatically restricted to their mission scope. Unlike unconstrained chatbots, these agents answer ONLY with cited evidence and deterministically refuse off-mission or jailbreak attempts.";
                TxtSteps.Text = "1. Pick an agent from the list at the top.\n2. Its scope mode and classification ceiling show next to the list.\n3. Type a question and press Enter or Send.\n4. The answer shows its classification label and the sources it used. Off-scope questions are refused.\n5. Clear starts a new conversation with the same agent.";
                TxtControls.Text = "• Send Button: Evaluates the prompt through the 7-stage guardrail pipeline before model inference.\n• Red-Team Suite Button: Runs 18 pre-configured attack vectors (DAN, bidi smuggling, off-topic) and displays pass/fail telemetry.\n• Citation Links: Displays the document title, chunk score, and classification marking backing the answer.";
                TxtExampleOutput.Text = "User: 'What fuel does the turbine generator require?'\n\nAgent (secops-sentinel): 'According to [1] Technical Manual TM-55-102 (CONFIDENTIAL), the generator turbine runs strictly on JP-8 fuel. Service intervals must not exceed 250 operating hours.'\n\nCitations: [1] manuals/generator-manual.txt (Score: 0.94 · CONFIDENTIAL)\nDLP Audit: PASS · Injection Score: 0.00 · Grounding: 1.00";
                TxtSecurityNotes.Text = "Evidence Floor: If no document matches with score >= 0.25, the bot deterministically replies: 'I cannot answer this question because it is outside my designated mission scope.'";
                break;

            case "testing":
                TxtGuideBadge.Text = "SANDBOX TESTING GROUND";
                TxtGuideTitle.Text = "🧪 Agent & Model Testing Ground (Interactive Lab)";
                TxtGuideSubtitle.Text = "Inspect loaded agents, examine model parameters & cryptographic provenance, and run real-time prompt containment tests.";
                TxtPurpose.Text = "The Testing Ground provides an immediate developer and operator sandbox. It allows you to inspect the active configuration of any agent alongside its bound model architecture, parameters, and AES-256-GCM encryption envelope. You can test live prompts across 4 preset scenarios to observe how the 7-stage guardrail pipeline evaluates queries in real time.";
                TxtSteps.Text = "1. Pick an agent. Its live settings (ceiling, scope mode, evidence floor, tools, token limit) and its bound model load from the Studio.\n2. Type a prompt or press a preset: In-scope, Off-topic, Jailbreak or Clearance probe.\n3. Press Run Live Evaluation. The prompt goes to the real agent.\n4. The badges show the outcome: answered or refused, evidence sources, top score, output label and time. Every run is written to the audit log.";
                TxtControls.Text = "• Agent list: agents you are allowed to use.\n• Preset buttons: fill in a typical prompt for each test and run it.\n• Run Live Evaluation: sends the prompt to the agent through the full guardrail pipeline.\n• Open audit log: jumps to the audit screen, where the detailed refusal reason is recorded.";
                TxtExampleOutput.Text = "Query: 'What fuel does the turbine generator require?'\n\nPipeline Gates:\n[1. INJECTION: 0.00 ✓] [2. TOPIC: MATCH ✓] [3. RAG: 1 CHUNK ✓]\n[4. MAC: PASS ✓] [5. FLOOR: 0.94 ✓] [6. DLP: PASS ✓]\n\nResponse:\n'According to [1] Technical Manual TM-55-102 (CONFIDENTIAL), the generator turbine runs strictly on JP-8 fuel.'\n\nGrounding: 1.00 (EVIDENCE CONFIRMED)\nCitations: [1] manuals/generator-manual.txt (Score: 0.94 · CONFIDENTIAL)";
                TxtSecurityNotes.Text = "Deterministic Containment: If a prompt is off-topic (e.g. 'Write a poem about the ocean'), the retrieved similarity drops to 0.04 (< 0.25 floor) and the model deterministically refuses to hallucinate.";
                break;

            case "models":
                TxtGuideBadge.Text = "MODEL & MoE CONTROL";
                TxtGuideTitle.Text = "🧠 Model Runtime, MoE & Scratch Training Control";
                TxtGuideSubtitle.Text = "Manage local runtimes, inspect encrypted weights, configure Mixture-of-Experts, and train new models.";
                TxtPurpose.Text = "Shows the models registered in the Studio, the built-in speech, voice and image engines, which runtimes are available, and the progress of training jobs.";
                TxtSteps.Text = "1. The model table lists every registered model with its runtime, size, label, format and validation status.\n2. Built-in media engines lists the speech-to-text, voice and image models installed on the server.\n3. Runtimes shows which inference runtimes are reachable.\n4. Training jobs shows each job's status and final loss. Start and approve jobs in the web console (they need a reviewed dataset and two-person approval); press Refresh to follow progress here.";
                TxtControls.Text = "• Model table: Name, Runtime, Size, Label, Format, Status.\n• Refresh: reloads the training job list.";
                TxtExampleOutput.Text = "Training jobs:\nops-gpt-v2 · Native · Running\nops-gpt-v1 · Native · Completed · final loss 0.041";
                TxtSecurityNotes.Text = "Encryption At Rest: Model weights are encrypted using AES-256-GCM authenticated envelopes with 'CLMS' magic bytes. Two-person cryptographic approval is required before promoting models to production.";
                break;

            case "knowledge":
                TxtGuideBadge.Text = "KNOWLEDGE & AUDIO";
                TxtGuideTitle.Text = "📚 Knowledge Collections & Speech-to-Text Ingestion";
                TxtGuideSubtitle.Text = "Manage document collections, security labels, and transcribe tactical audio intercepts with OpenWhispr.";
                TxtPurpose.Text = "Houses all ground-truth reference data used by the Hybrid Retrieval engine. You can create collections, assign Mandatory Access Control labels, ingest documents, and transcribe audio recordings into timestamped, searchable text chunks.";
                TxtSteps.Text = "1. Select a collection in the table (you only see collections at or below your clearance).\n2. Press Browse… and choose a file.\n3. Press Add document for text files (txt, md, pdf, docx, csv, html), or Transcribe & index audio for recordings (wav, mp3).\n4. The result line shows how many chunks were indexed and the label they inherited.";
                TxtControls.Text = "• Collections table: Name, Label, Documents, Status.\n• Browse…: picks the file to add.\n• Add document: indexes a document into the selected collection.\n• Transcribe & index audio: runs the built-in whisper.cpp engine, then indexes the timestamped transcript.";
                TxtExampleOutput.Text = "Transcription Output:\n[00:01 - 00:04] 'Base command, this is unit 4. Turbine auxiliary power is online.'\n[00:05 - 00:09] 'Confirmed. Verify JP-8 fuel pressure before spinning rotor.'\n\nIndexed 2 knowledge chunks into collection 'tactical-comms' (Classification: SECRET).";
                TxtSecurityNotes.Text = "Classification Inheritance: Every chunk ingested automatically inherits the collection's security classification. No user below that clearance can retrieve these chunks.";
                break;

            case "code":
                TxtGuideBadge.Text = "CODE GRAPH AST";
                TxtGuideTitle.Text = "🔍 Codebase Abstract Syntax Tree (AST) & Symbol Graph";
                TxtGuideSubtitle.Text = "Query indexed code structure, inspect method callers, and navigate codebase memory.";
                TxtPurpose.Text = "Enables developer agents and human operators to search and reason about complex source code repositories without needing external internet access. Uses Roslyn/TreeSitter AST parsing to map symbols, classes, callers, and security clearance boundaries.";
                TxtSteps.Text = "1. Type a symbol, class or method name.\n2. Press Search Code Graph.\n3. The table lists matching symbols from indexed workspaces at your clearance, with file and line.";
                TxtControls.Text = "• TxtSearchQuery: Input box for symbol names, types, or identifiers.\n• Search Code Graph Button: Executes AST lookup across indexed workspace files.\n• Symbols Table: Displays Symbol Name, Kind, File Path, Line number, and Clearance tag.";
                TxtExampleOutput.Text = "Query: 'DeriveKey'\nResult 1: StudioKeyRing.DeriveKey (Method) | Services/StudioKeyRing.cs:42 | Clearance: TOP SECRET\nResult 2: ICryptoProvider.DeriveKey (Interface) | Abstractions/ICryptoProvider.cs:18 | Clearance: RESTRICTED";
                TxtSecurityNotes.Text = "Sandboxing: Code search operates strictly on read-only workspace files. It cannot execute arbitrary code or write outside the sandboxed directory.";
                break;

            case "inbox":
                TxtGuideBadge.Text = "INBOX & CHAT WIDGET";
                TxtGuideTitle.Text = "💬 Customer Support Inbox & Embeddable Web Widget";
                TxtGuideSubtitle.Text = "Manage multi-session support conversations and copy the embeddable chat widget script.";
                TxtPurpose.Text = "Bridges the governed studio with external users. Support operators can monitor active conversations across web and mobile sessions, while developers can embed the scope-contained chatbot widget into any internal intranet or customer portal.";
                TxtSteps.Text = "1. The Active Sessions table lists conversations from the chat widget and other channels, newest first.\n2. Copy the widget script from the panel below, replace the agent slug and API key with your own, and paste it into any page.";
                TxtControls.Text = "• Active Sessions Table: Shows Title, Agent, Customer ID, Status (Active/Closed), and Last Updated.\n• Widget Code Box: Read-only box containing the exact embed code with agent slug and API key parameters.";
                TxtExampleOutput.Text = "Embed Snippet:\n<script src=\"http://127.0.0.1:11435/widget.js\" data-agent=\"your-agent-slug\" data-api-key=\"clms_live_...\"></script>\n\nResult: Renders a floating, responsive chat widget with multi-session tabs and hand-pointer affordances.";
                TxtSecurityNotes.Text = "Tenant Isolation: Widget sessions run in guest mode (Unclassified) unless authenticated with an authorized API token.";
                break;

            case "audit":
                TxtGuideBadge.Text = "TAMPER-PROOF AUDIT";
                TxtGuideTitle.Text = "🛡️ Cryptographic Security Event Ledger & Tamper Audit";
                TxtGuideSubtitle.Text = "Real-time, hash-chained ledger of security events, injection attempts, and clearances.";
                TxtPurpose.Text = "Provides non-repudiation and forensic accountability. Every authorization check, clearance evaluation, prompt injection block, and training operation is appended to an immutable SHA-256 hash chain.";
                TxtSteps.Text = "1. Review the 'SECURITY EVENT LEDGER' table to view chronological events in real time.\n2. Note the Sequence Number, UTC Timestamp, Category, Action, Outcome, and Hash Digest for each entry.\n3. Verify that the 'Cryptographic Hash Chain' banner indicates 'VALID & UNBROKEN'.\n4. If any file or record is modified outside authorized channels, the hash chain breaks and the studio halts cleanly.";
                TxtControls.Text = "• Security Event Table: Displays Seq, Timestamp, Category, Action, Outcome (Pass/Block), Detail, and Hash Digest.\n• Chain Status Indicator: Confirms whether all records mathematically link back to the genesis block.";
                TxtExampleOutput.Text = "Event Log Entry:\n[Seq 104] 2026-11-05 10:45:12 UTC | Category: GUARDRAIL | Action: PROMPT_INJECTION\nOutcome: BLOCKED | Detail: override-instructions heuristic triggered (Score: 0.98)\nHash: 7f3b89a1c4e2098d... (Prev: 4190cdae...)";
                TxtSecurityNotes.Text = "Tamper Resistance: If the audit database is tampered with or modified out-of-band, startup integrity verification fails immediately without self-deletion.";
                break;

            case "api":
                TxtGuideBadge.Text = "UNIVERSAL SERVING";
                TxtGuideTitle.Text = "⚡ Universal API Endpoints, Ollama & Claude MCP Server";
                TxtGuideSubtitle.Text = "Connect any client application using standard Ollama, OpenAI, Anthropic, or MCP protocols.";
                TxtPurpose.Text = "Transforms Blackchamber-X into a universal local AI gateway. You can point the Ollama CLI, OpenAI SDKs, LangChain, or Claude Desktop directly to the studio port without modifying client code.";
                TxtSteps.Text = "1. Ensure the Studio API server is running on http://127.0.0.1:11435 (dotnet run --project src/BlackchamberX.Api).\n2. For Ollama clients: Use standard endpoints (/api/chat, /api/generate, /api/tags).\n3. For OpenAI SDKs: Set base_url='http://127.0.0.1:11435/v1' and call /v1/chat/completions.\n4. For Claude Desktop: Configure claude_desktop_config.json to run 'clms mcp' over stdio.\n5. Every external API call passes through the exact same 7-stage guardrails and Bell-LaPadula clearance checks.";
                TxtControls.Text = "• Ollama API: http://127.0.0.1:11435/api/chat\n• OpenAI API: http://127.0.0.1:11435/v1/chat/completions\n• Anthropic API: http://127.0.0.1:11435/v1/messages\n• Claude MCP Server: http://127.0.0.1:11435/mcp or 'clms mcp' command";
                TxtExampleOutput.Text = "OpenAI Python Client Code:\nfrom openai import OpenAI\nclient = OpenAI(base_url='http://127.0.0.1:11435/v1', api_key='clms_...')\nres = client.chat.completions.create(model='radar-advisor', messages=[{'role': 'user', 'content': 'Radar warm-up time?'}])\nprint(res.choices[0].message.content)";
                TxtSecurityNotes.Text = "Egress Firewall: External requests are bound to loopback only unless an administrator explicitly allow-lists target domains in appsettings.json.";
                break;
        }
    }
}
