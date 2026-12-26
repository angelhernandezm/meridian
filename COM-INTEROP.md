# Calling Meridian from COM (VB6, Visual FoxPro, Delphi, VBA)

`Meridian.Interop.Com` exposes five COM-creatable classes backed by Meridian's normal pipeline (models, embeddings, memory, agents, images). It uses .NET's built-in [COM hosting](https://learn.microsoft.com/dotnet/core/native-interop/expose-components-to-com) feature (`EnableComHosting`), not the classic .NET Framework `regasm`/`tlbexp` toolchain — the project still produces an ordinary in-proc COM server your existing VB6/VFP/Delphi/VBA code calls the same way.

| ProgId | Interface | Purpose |
|---|---|---|
| `Meridian.ChatService` | `IMeridianChatService` | Stateless, single-turn chat, blocking or in the background |
| `Meridian.EmbeddingService` | `IMeridianEmbeddingService` | Text → vector, cosine similarity |
| `Meridian.MemoryService` | `IMeridianMemoryService` | Long-term memory (remember/recall/forget) |
| `Meridian.AgentService` | `IMeridianAgentService` | Multi-turn sessions with a named agent, with tools and agents of your own |
| `Meridian.ImageService` | `IMeridianImageService` | Image generation, editing, and vision analysis |

All five are dual interfaces (`IDispatch` + vtable), so both early binding (with IntelliSense, once you've added a reference) and late binding (`CreateObject`) work.

## 1. Configure, then publish

Because a COM caller cannot run the C# fluent builder, `Meridian.Interop.Com` configures itself entirely from environment variables (see the table below) the first time any of its classes is used. Set what you need, then publish:

```bash
# 32-bit — required for VB6 and Visual FoxPro 9, which are 32-bit only
dotnet publish src/Meridian.Interop.Com -r win-x86 --self-contained false -c Release

# 64-bit — for Delphi/VBA hosts that are themselves 64-bit (match your host's bitness)
dotnet publish src/Meridian.Interop.Com -r win-x64 --self-contained false -c Release
```

Each publish produces `Meridian.Interop.Com.comhost.dll` alongside `Meridian.Interop.Com.dll` and its dependencies in `bin/Release/net10.0/<rid>/publish/`.

> **Bitness matters.** A COM client can only load a server of its own bitness. VB6 and Visual FoxPro 9 are always 32-bit, so they need the `win-x86` publish. Delphi and VBA (Office) match whatever bitness the host process is — check which Office/Delphi build you have before registering.

## 2. Register the server

From an elevated (Administrator) command prompt, in the publish folder:

```bash
regsvr32 Meridian.Interop.Com.comhost.dll
```

This registers the classes and the type library ("Meridian AI framework").

To unregister later: `regsvr32 /u Meridian.Interop.Com.comhost.dll`.

Register the matching bitness in the matching registry hive: a 32-bit `regsvr32` (run from `%WINDIR%\SysWOW64\regsvr32.exe` on a 64-bit OS) registers under `HKCR\WOW6432Node` for 32-bit clients; the native 64-bit `regsvr32` registers for 64-bit clients. If you need both VB6/VFP (32-bit) and a 64-bit Delphi app to use Meridian side by side, register both publishes — they coexist under different registry hives.

## 3. Environment variables

Secrets (API keys) use the **same** variables as the rest of Meridian (`Meridian.Models`), so if you already have Meridian configured for a .NET host on the same machine, nothing extra is needed there:

| Variable | Purpose |
|---|---|
| `MERIDIAN_AZURE_OPENAI_API_KEY`, `MERIDIAN_OPENAI_API_KEY`, `MERIDIAN_ANTHROPIC_API_KEY`, `MERIDIAN_GEMINI_API_KEY`, `MERIDIAN_PERPLEXITY_API_KEY`, `MERIDIAN_AZURE_AI_INFERENCE_API_KEY` | API keys |

The COM host additionally reads these **non-secret** selection variables (set only the ones for your chosen provider):

| Variable | Example |
|---|---|
| `MERIDIAN_DEFAULT_PROVIDER` | `AzureOpenAI`, `OpenAI`, `Anthropic`, `Gemini`, `Perplexity`, or `AzureAIInference` |
| `MERIDIAN_EMBEDDINGS_PROVIDER` | `OpenAI`, `Gemini`, `AzureOpenAI` or `AzureAIInference`. Leave it out to use the default provider; if that has no embeddings (Anthropic, Perplexity), memory and the assistant's search go by words |
| `MERIDIAN_TIMEOUT_SECONDS` | `300` (the default is 100) |
| `MERIDIAN_AZURE_OPENAI_RESOURCE_NAME` | `my-resource` |
| `MERIDIAN_AZURE_OPENAI_CHAT_DEPLOYMENT` | `gpt-4o` |
| `MERIDIAN_AZURE_OPENAI_EMBEDDING_DEPLOYMENT` | `text-embedding-3-small` |
| `MERIDIAN_AZURE_OPENAI_IMAGE_DEPLOYMENT` | `gpt-image-1` (leave unset to disable `Meridian.ImageService` generation/editing for Azure OpenAI) |
| `MERIDIAN_AZURE_OPENAI_USE_AAD` | `true` / `false` |
| `MERIDIAN_OPENAI_CHAT_MODEL` / `MERIDIAN_OPENAI_EMBEDDING_MODEL` / `MERIDIAN_OPENAI_IMAGE_MODEL` | `gpt-4o-mini` / `text-embedding-3-small` / `gpt-image-1` |
| `MERIDIAN_OPENAI_BASE_URL` / `MERIDIAN_ANTHROPIC_BASE_URL` | Another address for the service, such as a gateway |
| `MERIDIAN_ANTHROPIC_CHAT_MODEL` | `claude-sonnet-5-6` |
| `MERIDIAN_ANTHROPIC_EFFORT` | `Low`, `Medium`, `High`, `ExtraHigh` or `Max`. Leave it out for models without this setting |
| `MERIDIAN_ANTHROPIC_MAX_OUTPUT_TOKENS` | `16000` (the default) |
| `MERIDIAN_ANTHROPIC_PROMPT_CACHING` | `FiveMinutes` (the default), `OneHour` or `Off` |
| `MERIDIAN_GEMINI_CHAT_MODEL` / `MERIDIAN_GEMINI_EMBEDDING_MODEL` | `gemini-2.5-flash` / `text-embedding-004` |
| `MERIDIAN_PERPLEXITY_CHAT_MODEL` | `sonar-pro` |
| `MERIDIAN_AZURE_AI_INFERENCE_ENDPOINT` / `_CHAT_MODEL` / `_EMBEDDING_MODEL` | |

Set machine-wide variables with `setx /M NAME value` from an elevated prompt, then **restart** the COM client application (environment variables are read when the process starts).

`Meridian.AgentService` comes with one agent, `assistant`. Your program can register its own, see [Your own agents and tools](#your-own-agents-and-tools-any-host-shown-in-vb6).

## 4. Calling it

### VB6 (late binding)

```vb
Dim chat As Object
Set chat = CreateObject("Meridian.ChatService")
Debug.Print chat.Chat("What's 2 + 2?")
```

### VB6 / VBA (early binding, with IntelliSense)

Check **Meridian AI framework** under Project > References (Tools > References in VBA), then:

```vb
Dim chat As New MeridianChatService
MsgBox chat.ChatWithInstructions("Reply in one short sentence.", "Capital of France?")
```

VB6 and VBA can't pass arrays to these classes through early binding, a limit of the language. For `EmbeddingService.CosineSimilarity`, `ImageService.Edit` and `ImageService.Analyze`, declare the variable `As Object`. Everything else works both ways.

### Visual FoxPro

```foxpro
loChat = CREATEOBJECT("Meridian.ChatService")
? loChat.Chat("Summarize FoxPro in one sentence.")

loMemory = CREATEOBJECT("Meridian.MemoryService")
lcId = loMemory.Remember("The customer prefers email over phone calls.")
loFacts = loMemory.Recall("How does the customer like to be contacted?", 3)
FOR i = 1 TO ALEN(loFacts)
    ? loFacts(i)
ENDFOR
```

### Delphi

```pascal
uses ComObj;

var
  Chat: OleVariant;
begin
  Chat := CreateOleObject('Meridian.ChatService');
  ShowMessage(Chat.Chat('What''s the weather like in general in October?'));
end;
```

### Multi-turn agent session (any host, shown in VB6)

```vb
Dim agentSvc As Object, sessionId As String
Set agentSvc = CreateObject("Meridian.AgentService")
sessionId = agentSvc.CreateSession("assistant")

Debug.Print agentSvc.Run(sessionId, "My name is Angel.")
Debug.Print agentSvc.Run(sessionId, "What's my name?")   ' remembers the first turn

agentSvc.CloseSession sessionId
```

### Staying responsive, cancelling, and cut-off replies (any host, shown in VB6)

`Chat` and `Run` block until the reply is there. `StartChat` returns at once, and your program asks for the result while it handles its events:

```vb
Dim chat As Object, id As String
Set chat = CreateObject("Meridian.ChatService")
id = chat.StartChat("Be concise.", "Explain COM apartments.")

Do While chat.WaitForReply(id, 100) = "running"
    DoEvents
    If userCancelled Then chat.CancelChat id
Loop

If chat.WaitForReply(id, 0) = "completed" Then
    Debug.Print chat.GetReply(id)
    If chat.GetFinishReason(id) = "length" Then Debug.Print "(the reply was cut off)"
End If
chat.CloseChat id
```

The states are `running`, `completed`, `cancelled` and `failed`. After `failed`, `GetReply` raises the error. The finish reasons are `stop` (a complete reply), `length` (cut off) and `content_filter` (the model declined). After the blocking `Chat`, read `chat.LastFinishReason`.

### Your own agents and tools (any host, shown in VB6)

A tool is a function of your program that the model can ask for. Describe it with a [JSON Schema](https://json-schema.org/learn/getting-started-step-by-step) of its parameters, give it to an agent, and answer when the model asks:

```vb
Dim agents As Object, session As String, answer As String
Set agents = CreateObject("Meridian.AgentService")

agents.RegisterTool "get_stock", "Gets how many units of a product are in stock.", _
    "{""type"":""object"",""properties"":{""product"":{""type"":""string""}},""required"":[""product""]}"
agents.RegisterAgent "clerk", "You answer questions about our stock.", "get_stock"

session = agents.CreateSession("clerk")
agents.StartRun session, "Do we have any blue mugs left?"
Do
    Select Case agents.WaitForRun(session, 100)
        Case "running": DoEvents
        Case "tool"
            ' GetToolArguments returns JSON, such as {"product":"blue mug"}
            If agents.GetToolName(session) = "get_stock" Then answer = LookUpStock(agents.GetToolArguments(session))
            agents.SubmitToolResult session, answer
        Case Else: Exit Do
    End Select
Loop
Debug.Print agents.GetReply(session)   ' raises the error if the run failed
agents.CloseSession session
```

- Your code runs between two calls to `WaitForRun`, on your program's own thread. Meridian never calls into your program.
- If a tool fails, return a text that says so. The model can then try something else.
- An agent with registered tools needs `StartRun`. `Run` refuses it, because your program couldn't answer while it is blocked.
- Separate several tools with commas. The built-in `search` tool searches what `Meridian.MemoryService` remembers.
- Agents and tools last until your program ends, so register them when it starts.

### Image generation (any host, shown in VB6)

```vb
Dim imageSvc As Object, imgBytes() As Byte
Set imageSvc = CreateObject("Meridian.ImageService")

imgBytes = imageSvc.Generate("a lighthouse at sunset, watercolor style", 1024, 1024)

' Write the bytes to a file
Dim fileNum As Integer
fileNum = FreeFile
Open "lighthouse.png" For Binary Access Write As #fileNum
Put #fileNum, 1, imgBytes
Close #fileNum
```

`Meridian.ImageService.Generate`/`.Edit` only work when the default (or explicitly configured) provider supports image generation — currently AzureOpenAI (`MERIDIAN_AZURE_OPENAI_IMAGE_DEPLOYMENT`) and OpenAI (`MERIDIAN_OPENAI_IMAGE_MODEL`). `.Analyze` (vision) works with any vision-capable chat model. Calling `.Generate`/`.Edit` against a provider without image support (e.g. Anthropic, Perplexity) raises a COM error explaining which deployment/model to set.

## Changing the interfaces

Add new members at the end of an interface with the next `DispId`, repeat them in `src/Meridian.Interop.Com/TypeLibrary/Meridian.Interop.Com.idl`, and compile the two `.tlb` files again as described at the top of that file. The unit tests fail while the three differ.

`tests/com-smoke` holds a script that calls the registered classes, and a stand-in for the model provider, so it needs no key. CI runs both on Windows, in 32 and 64 bits.

## Error handling

A .NET exception thrown from any of these methods is translated by the CCW into a COM error (`HRESULT` + rich error description), which VB6/VFP/Delphi surface as a normal runtime error (`Err.Description` in VB6/VBA, the exception message in Delphi). Wrap calls in your host language's usual error handling (`On Error`, `TRY...CATCH`, Delphi `try/except`).

## Troubleshooting

- **"Class not registered"** — `regsvr32` wasn't run, or was run with the wrong bitness's `regsvr32.exe`.
- **"ActiveX component can't create object"** — the comhost's dependent DLLs aren't next to it (always register from inside the `publish/` folder, don't copy just the `.comhost.dll`), or the wrong Visual C++/.NET runtime is installed for a self-contained publish.
- **"Meridian AI framework" is missing from the references** — `regsvr32` wasn't run as Administrator, or was run with another bitness than your development tool. The classes still work through late binding.
- **Changes to environment variables don't take effect** — restart the calling application; environment variables are captured at process start.
