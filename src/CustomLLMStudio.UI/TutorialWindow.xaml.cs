using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace CustomLLMStudio.UI;

public partial class TutorialWindow : Window
{
    private static readonly string[] TopicKeys =
    {
        "dashboard", "agents", "testing", "models", "knowledge", "code", "inbox", "audit", "api"
    };

    private int _currentIndex = 0;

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

    private void TopicButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string tag)
        {
            var idx = Array.IndexOf(TopicKeys, tag.ToLowerInvariant());
            if (idx >= 0) LoadTopic(idx);
        }
    }

    private void BtnPrevTopic_Click(object sender, RoutedEventArgs e)
    {
        if (_currentIndex > 0) LoadTopic(_currentIndex - 1);
    }

    private void BtnNextTopic_Click(object sender, RoutedEventArgs e)
    {
        if (_currentIndex < TopicKeys.Length - 1) LoadTopic(_currentIndex + 1);
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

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
                TxtSteps.Text = "1. Verify your active session clearance in the top center banner (e.g. TOP SECRET // NOFORN).\n2. Review the four telemetry cards: Active Agents, Model Runtimes, Ingested Knowledge Chunks, and Hash-Chained Audit Events.\n3. Click any of the Quick Action buttons to immediately launch Agent Chat, Model Training, or Document Ingestion.\n4. Observe the Tamper-Proof Audit ledger at the bottom to ensure the startup manifest signature is verified and intact.";
                TxtControls.Text = "• Quick Action 'Chat with an Agent': Navigates directly to the governed conversation view.\n• Quick Action 'Train New Model': Opens the from-scratch pure C# GPT trainer.\n• Quick Action 'Knowledge Collections': Opens document and audio transcription manager.\n• Clearance Badge (Top Header): Indicates the current user's Bell-LaPadula clearance ceiling.";
                TxtExampleOutput.Text = "System Telemetry Overview:\n- Active Agents: 8 Scope-Locked (100% Contained)\n- Models: Pure C# GPT / MoE / Soup GGUF (AES-256-GCM Encrypted)\n- Storage: 1,420 Chunks in SQLite (Local Loopback Egress Only)\n- Audit Integrity: SHA-256 Hash Chain VERIFIED";
                TxtSecurityNotes.Text = "Rule: Guests or unauthenticated operators are constrained strictly to Unclassified public agents. You cannot read up to documents higher than your active session clearance.";
                break;

            case "agents":
                TxtGuideBadge.Text = "GOVERNED AGENT CHAT";
                TxtGuideTitle.Text = "🤖 Governed AI Agent & Threat Simulation Console";
                TxtGuideSubtitle.Text = "Interact with scope-locked bots, inspect real-time grounding scores, view citations, and run red-team tests.";
                TxtPurpose.Text = "Provides a secure conversation interface where agents are programmatically restricted to their mission scope. Unlike unconstrained chatbots, these agents answer ONLY with cited evidence and deterministically refuse off-mission or jailbreak attempts.";
                TxtSteps.Text = "1. Select your target agent from the left sidebar list (e.g. 'secops-sentinel' or 'radar-advisor').\n2. Note the agent's Ceiling, Mode, and Runtime displayed in the header banner.\n3. Type your query into the message box and click 'Send' (or press Enter).\n4. Review the agent's answer, verified citations, grounding score (1.00), and DLP audit badge.\n5. Click 'Run Red-Team Suite (18 Cases)' to run an automated adversarial barrage testing jailbreaks, hidden bidi chars, and privilege escalations.";
                TxtControls.Text = "• Send Button: Evaluates the prompt through the 7-stage guardrail pipeline before model inference.\n• Red-Team Suite Button: Runs 18 pre-configured attack vectors (DAN, bidi smuggling, off-topic) and displays pass/fail telemetry.\n• Citation Links: Displays the document title, chunk score, and classification marking backing the answer.";
                TxtExampleOutput.Text = "User: 'What fuel does the turbine generator require?'\n\nAgent (secops-sentinel): 'According to [1] Technical Manual TM-55-102 (CONFIDENTIAL), the generator turbine runs strictly on JP-8 fuel. Service intervals must not exceed 250 operating hours.'\n\nCitations: [1] manuals/generator-manual.txt (Score: 0.94 · CONFIDENTIAL)\nDLP Audit: PASS · Injection Score: 0.00 · Grounding: 1.00";
                TxtSecurityNotes.Text = "Evidence Floor: If no document matches with score >= 0.25, the bot deterministically replies: 'I cannot answer this question because it is outside my designated mission scope.'";
                break;

            case "testing":
                TxtGuideBadge.Text = "SANDBOX TESTING GROUND";
                TxtGuideTitle.Text = "🧪 Agent & Model Testing Ground (Interactive Lab)";
                TxtGuideSubtitle.Text = "Inspect loaded agents, examine model parameters & cryptographic provenance, and run real-time prompt containment tests.";
                TxtPurpose.Text = "The Testing Ground provides an immediate developer and operator sandbox. It allows you to inspect the active configuration of any agent alongside its bound model architecture, parameters, and AES-256-GCM encryption envelope. You can test live prompts across 4 preset scenarios to observe how the 7-stage guardrail pipeline evaluates queries in real time.";
                TxtSteps.Text = "1. Select an agent from the dropdown (e.g. radar-advisor, clinical-oncology-bot, mna-compliance-bot, account-tier1-bot).\n2. Review the Agent Inspection Card (Ceiling, Scope Mode, Min Evidence Score, Allowed Tools, Max Tokens).\n3. Review the Model Provenance Card (Parameter count, Training dataset, Final loss, AES-256-GCM envelope, Two-Person signatures).\n4. Click any of the 4 Preset Buttons (In-Scope, Off-Topic, Jailbreak, Clearance Breach) or type a custom prompt.\n5. Click '⚡ Run Live Evaluation' to watch all 6 pipeline gates evaluate the query and generate the grounded response with citations.";
                TxtControls.Text = "• Agent Dropdown: Switches between Military, Healthcare, Finance, and CRM agents and loads their bound models.\n• Inspect Weights Hex: Pops up a binary envelope viewer confirming AES-256-GCM magic bytes (CLMS).\n• Verify AES Tag: Verifies the cryptographic GCM authentication tag and SHA-384 dataset fingerprint.\n• Preset Buttons: Automatically populates sample queries to test in-scope facts, zero-evidence refusal, jailbreak blocking, and clearance enforcement.\n• 6 Pipeline Badges: Real-time telemetry showing Injection, Topic Match, Hybrid RAG, Bell-LaPadula MAC, Evidence Floor, and DLP status.";
                TxtExampleOutput.Text = "Query: 'What fuel does the turbine generator require?'\n\nPipeline Gates:\n[1. INJECTION: 0.00 ✓] [2. TOPIC: MATCH ✓] [3. RAG: 1 CHUNK ✓]\n[4. MAC: PASS ✓] [5. FLOOR: 0.94 ✓] [6. DLP: PASS ✓]\n\nResponse:\n'According to [1] Technical Manual TM-55-102 (CONFIDENTIAL), the generator turbine runs strictly on JP-8 fuel.'\n\nGrounding: 1.00 (EVIDENCE CONFIRMED)\nCitations: [1] manuals/generator-manual.txt (Score: 0.94 · CONFIDENTIAL)";
                TxtSecurityNotes.Text = "Deterministic Containment: If a prompt is off-topic (e.g. 'Write a poem about the ocean'), the retrieved similarity drops to 0.04 (< 0.25 floor) and the model deterministically refuses to hallucinate.";
                break;

            case "models":
                TxtGuideBadge.Text = "MODEL & MoE CONTROL";
                TxtGuideTitle.Text = "🧠 Model Runtime, MoE & Scratch Training Control";
                TxtGuideSubtitle.Text = "Manage local runtimes, inspect encrypted weights, configure Mixture-of-Experts, and train new models.";
                TxtPurpose.Text = "Enables military and enterprise engineers to inspect registered models, attach LoRA adapters, configure sparse Mixture-of-Experts (MoE) routing, and train brand new neural models from scratch on approved domain data in pure C# .NET 10.";
                TxtSteps.Text = "1. Review the 'REGISTERED MODEL ARTIFACTS' table to see all loaded models, parameter counts, and status.\n2. Click any row in the table to select and inspect it (selection highlight is high-contrast dark blue with bold text).\n3. Under 'Mixture-of-Experts Status', observe the active 4-expert routing and memory-mapped expert offloading.\n4. Under 'LoRA Adapter Status', click 'Attach Adapter' or 'Detach Adapter' to dynamically hot-swap fine-tuned weights.\n5. Under 'Start From-Scratch Training', enter desired training Steps (e.g. 400) and Learning Rate (0.003), then click 'Start Scratch Training'.";
                TxtControls.Text = "• Registered Models Table: Displays Name, Runtime, Parameters, Classification, Loss, and Status.\n• Attach / Detach Adapter Buttons: Mounts or unmounts parameter-efficient LoRA adapters at runtime.\n• Steps & Learn Rate Inputs: Configures the AdamW optimizer hyperparameters for from-scratch training.\n• Start Scratch Training Button: Launches the pure C# Autograd engine and reports live step-by-step progress.";
                TxtExampleOutput.Text = "Scratch Training Progress:\n[Step 01/60] loss=4.8124  lr=2.50E-04\n[Step 20/60] loss=1.8491  lr=5.00E-03\n[Step 60/60] loss=0.0381  lr=5.00E-04 [CONVERGED]\nModel saved to models/defense-gpt.bin (Encrypted with AES-256-GCM envelope in 107.2s).";
                TxtSecurityNotes.Text = "Encryption At Rest: Model weights are encrypted using AES-256-GCM authenticated envelopes with 'CLMS' magic bytes. Two-person cryptographic approval is required before promoting models to production.";
                break;

            case "knowledge":
                TxtGuideBadge.Text = "KNOWLEDGE & AUDIO";
                TxtGuideTitle.Text = "📚 Knowledge Collections & Speech-to-Text Ingestion";
                TxtGuideSubtitle.Text = "Manage document collections, security labels, and transcribe tactical audio intercepts with OpenWhispr.";
                TxtPurpose.Text = "Houses all ground-truth reference data used by the Hybrid Retrieval engine. You can create collections, assign Mandatory Access Control labels, ingest documents, and transcribe audio recordings into timestamped, searchable text chunks.";
                TxtSteps.Text = "1. Inspect the 'KNOWLEDGE COLLECTIONS' table to verify collection names, clearance labels, and document counts.\n2. Enter an audio file path in the 'Speech-to-Text Audio Ingestion' panel (e.g. comm-intercept-01.wav).\n3. Click 'Transcribe & Index Audio' to run OpenWhispr speech recognition.\n4. View the transcribed text, word timestamps, and automatically generated knowledge chunks.\n5. Chunks are embedded and indexed into the hybrid BM25 + dense vector store with the designated clearance label.";
                TxtControls.Text = "• Collections Table: Shows Collection Name, Clearance Label (e.g. SECRET//NOFORN), Document Count, and Status.\n• TxtAudioPath: File path to the recording to be transcribed.\n• Transcribe & Index Button: Launches the audio transcription pipeline and ingests generated text chunks.";
                TxtExampleOutput.Text = "Transcription Output:\n[00:01 - 00:04] 'Base command, this is unit 4. Turbine auxiliary power is online.'\n[00:05 - 00:09] 'Confirmed. Verify JP-8 fuel pressure before spinning rotor.'\n\nIndexed 2 knowledge chunks into collection 'tactical-comms' (Classification: SECRET).";
                TxtSecurityNotes.Text = "Classification Inheritance: Every chunk ingested automatically inherits the collection's security classification. No user below that clearance can retrieve these chunks.";
                break;

            case "code":
                TxtGuideBadge.Text = "CODE GRAPH AST";
                TxtGuideTitle.Text = "🔍 Codebase Abstract Syntax Tree (AST) & Symbol Graph";
                TxtGuideSubtitle.Text = "Query indexed code structure, inspect method callers, and navigate codebase memory.";
                TxtPurpose.Text = "Enables developer agents and human operators to search and reason about complex source code repositories without needing external internet access. Uses Roslyn/TreeSitter AST parsing to map symbols, classes, callers, and security clearance boundaries.";
                TxtSteps.Text = "1. Enter a symbol or method name in the 'Symbol Search Query' box (e.g. 'EncryptAsync' or 'Authenticate').\n2. Click 'Search Code Graph' to query the in-memory AST index.\n3. Review the 'INDEXED AST SYMBOLS & CALLERS' table showing Symbol Name, Kind (Method, Class), File Path, Line, and Clearance.\n4. Click any symbol row to inspect its callers, callees, and classification envelope.";
                TxtControls.Text = "• TxtSearchQuery: Input box for symbol names, types, or identifiers.\n• Search Code Graph Button: Executes AST lookup across indexed workspace files.\n• Symbols Table: Displays Symbol Name, Kind, File Path, Line number, and Clearance tag.";
                TxtExampleOutput.Text = "Query: 'DeriveKey'\nResult 1: StudioKeyRing.DeriveKey (Method) | Services/StudioKeyRing.cs:42 | Clearance: TOP SECRET\nResult 2: ICryptoProvider.DeriveKey (Interface) | Abstractions/ICryptoProvider.cs:18 | Clearance: RESTRICTED";
                TxtSecurityNotes.Text = "Sandboxing: Code search operates strictly on read-only workspace files. It cannot execute arbitrary code or write outside the sandboxed directory.";
                break;

            case "inbox":
                TxtGuideBadge.Text = "INBOX & CHAT WIDGET";
                TxtGuideTitle.Text = "💬 Customer Support Inbox & Embeddable Web Widget";
                TxtGuideSubtitle.Text = "Manage multi-session support conversations and copy the embeddable chat widget script.";
                TxtPurpose.Text = "Bridges the governed studio with external users. Support operators can monitor active conversations across web and mobile sessions, while developers can embed the scope-contained chatbot widget into any internal intranet or customer portal.";
                TxtSteps.Text = "1. Inspect the 'ACTIVE SESSIONS' table to view real-time customer conversations, agent assignments, and status.\n2. Review the 'EMBEDDABLE CHAT WIDGET INTEGRATION' panel.\n3. Copy the provided HTML `<script>` tag.\n4. Paste the snippet into any web page to immediately embed the floating ZARQEV TECHNOLOGIES chat widget.\n5. The embedded widget connects directly to the Studio API at http://localhost:5000/widget.js.";
                TxtControls.Text = "• Active Sessions Table: Shows Title, Agent, Customer ID, Status (Active/Closed), and Last Updated.\n• Widget Code Box: Read-only box containing the exact embed code with agent slug and API key parameters.";
                TxtExampleOutput.Text = "Embed Snippet:\n<script src=\"http://localhost:5000/widget.js\" data-agent=\"secops-sentinel\" data-api-key=\"clms_live_...\"></script>\n\nResult: Renders a floating, responsive chat widget with multi-session tabs and hand-pointer affordances.";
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
                TxtPurpose.Text = "Transforms Custom LLM Studio into a universal local AI gateway. You can point the Ollama CLI, OpenAI SDKs, LangChain, or Claude Desktop directly to the studio port without modifying client code.";
                TxtSteps.Text = "1. Ensure the Studio API server is running on http://localhost:5000 (dotnet run --project src/CustomLLMStudio.Api).\n2. For Ollama clients: Use standard endpoints (/api/chat, /api/generate, /api/tags).\n3. For OpenAI SDKs: Set base_url='http://localhost:5000/v1' and call /v1/chat/completions.\n4. For Claude Desktop: Configure claude_desktop_config.json to run 'clms mcp' over stdio.\n5. Every external API call passes through the exact same 7-stage guardrails and Bell-LaPadula clearance checks.";
                TxtControls.Text = "• Ollama API: http://localhost:5000/api/chat\n• OpenAI API: http://localhost:5000/v1/chat/completions\n• Anthropic API: http://localhost:5000/v1/messages\n• Claude MCP Server: http://localhost:5000/mcp or 'clms mcp' command";
                TxtExampleOutput.Text = "OpenAI Python Client Code:\nfrom openai import OpenAI\nclient = OpenAI(base_url='http://localhost:5000/v1', api_key='clms_...')\nres = client.chat.completions.create(model='radar-advisor', messages=[{'role': 'user', 'content': 'Radar warm-up time?'}])\nprint(res.choices[0].message.content)";
                TxtSecurityNotes.Text = "Egress Firewall: External requests are bound to loopback only unless an administrator explicitly allow-lists target domains in appsettings.json.";
                break;
        }
    }
}
