' Calls the registered COM classes the way VB6, VFP and VBA do, against stand_in.py.
'
' Usage, with stand_in.py running:
'   set MERIDIAN_DEFAULT_PROVIDER=Anthropic
'   set MERIDIAN_ANTHROPIC_API_KEY=stand-in
'   set MERIDIAN_ANTHROPIC_BASE_URL=http://127.0.0.1:8099
'   cscript //nologo smoke.vbs
Option Explicit
Dim failures, chat, agents, memory, id, state, started, message

Sub Check(name, actual, expected)
    If actual = expected Then
        WScript.Echo "ok    " & name
    Else
        WScript.Echo "FAIL  " & name & ": expected """ & expected & """, got """ & actual & """"
        failures = failures + 1
    End If
End Sub

failures = 0
Set chat = CreateObject("Meridian.ChatService")
Check "chat", chat.Chat("hello"), "You said: hello"
Check "finish reason", chat.LastFinishReason, "stop"
Check "chat with instructions", chat.ChatWithInstructions("Be brief.", "hello"), "You said: hello"
chat.Chat "this gets cut off"
Check "cut-off reply is reported", chat.LastFinishReason, "length"

id = chat.StartChat("", "in the background")
Check "background chat ends", chat.WaitForReply(id, 20000), "completed"
Check "background reply", chat.GetReply(id), "You said: in the background"
chat.CloseChat id

started = Timer
id = chat.StartChat("", "slow")
Check "slow chat is still running", chat.WaitForReply(id, 500), "running"
chat.CancelChat id
Check "cancelled chat", chat.WaitForReply(id, 1000), "cancelled"
Check "cancelling is quick", (Timer - started) < 15, True
chat.CloseChat id

On Error Resume Next
chat.Chat "wrong key"
message = Err.Description
On Error GoTo 0
Check "service error reaches the caller", InStr(message, "invalid x-api-key") > 0, True

Set memory = CreateObject("Meridian.MemoryService")
memory.Remember "The customer prefers email."
memory.Remember "The office is in Madrid."
' VBScript can hold an array of strings but not read it, so this only checks that it is one. VB6 and VBA can.
Check "memory without embeddings", VarType(memory.Recall("Where is the office?", 1)), 8192 + 8

Set agents = CreateObject("Meridian.AgentService")
id = agents.CreateSession("assistant")
Check "built-in agent", agents.Run(id, "hello"), "You said: hello"
agents.CloseSession id

agents.RegisterTool "get_weather", "Gets the weather in a city.", "{""type"":""object"",""properties"":{""city"":{""type"":""string""}},""required"":[""city""]}"
agents.RegisterAgent "weather", "Answer questions about the weather.", "get_weather, search"
id = agents.CreateSession("weather")
agents.StartRun id, "What is the weather?"
Check "agent asks for the tool", agents.WaitForRun(id, 20000), "tool"
Check "tool name", agents.GetToolName(id), "get_weather"
message = agents.GetToolArguments(id)
Check "tool arguments", Left(message, 10) & Mid(message, 12), "{""city"":""Mlaga""}" ' without the accented letter, which some code pages can't hold
agents.SubmitToolResult id, "Sunny"
Check "agent ends", agents.WaitForRun(id, 20000), "completed"
Check "agent reply", agents.GetReply(id), "You said: Sunny"
Check "agent finish reason", agents.GetFinishReason(id), "stop"
agents.CloseSession id

On Error Resume Next
agents.CreateSession "nobody"
message = Err.Description
On Error GoTo 0
Check "unknown agent has a message", InStr(message, "nobody") > 0, True

WScript.Echo failures & " failed"
WScript.Quit failures
