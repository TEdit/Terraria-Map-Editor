# Connect an agent to TEdit

Open the world you want your agent to inspect. Before each editing session, **save a separate backup copy of the world**. TEdit also asks connected agents to remind you before their first edit.

1. In TEdit settings, expand **MCP** and enable the server. Every client needs a token.
2. For inspection only, leave **Allow edits, undo and saving** unchecked. A fresh Avalonia setup starts with edits disabled. The WPF editor allows them by default once you turn the server on. To run JavaScript or Lua, enable both edits and scripts. Save your settings.
3. Reopen **MCP** in settings. Enter a client profile name and select **Create token**. Create a separate profile for each client you want to manage independently.
4. Expand **Connect an agent**, choose your client, and select **Check connection**. Copy or export the preview. For an existing client config, merge the single `tedit` entry into its server list. If the preview shows a PowerShell command, run it in PowerShell. TEdit's local bridge reads the selected token from your profile store.
5. Reload the client’s MCP servers or start a new agent session. Ask **“What are the dimensions of the world open in TEdit?”** The answer should match your world. Your agent may ask you to approve individual tool calls.

Codex CLI and a generic MCP client completed the full editing and reconnect test. Copilot CLI completed editing and undo. Its reconnect check is pending. The remaining entries provide setup instructions with partial or unverified compatibility.

| Client | Where to put the preview |
| --- | --- |
| GitHub Copilot in VS Code | Run **MCP: Open User Configuration** in the Command Palette, or use `.vscode/mcp.json` in your workspace. Start the **tedit** server and select its tools in Agent mode. [VS Code instructions](https://code.visualstudio.com/docs/agent-customization/mcp-servers) |
| GitHub Copilot CLI | Merge the entry into `~/.copilot/mcp-config.json`. To test a separate JSON file for one session, run `copilot --additional-mcp-config @tedit-agent.json`. [Copilot CLI instructions](https://docs.github.com/en/copilot/how-tos/copilot-cli/customize-copilot/add-mcp-servers) |
| Claude Code | Run the user-scope command from the preview, or merge the workspace preview into `.mcp.json`. Use `claude mcp list` to check registration. [Claude Code instructions](https://code.claude.com/docs/en/mcp) |
| Claude Desktop | Open **Settings** > **Developer** > **Edit Config**. Merge the entry into `claude_desktop_config.json`, then quit and reopen Claude Desktop. The bridge runs from the same installation as TEdit. [Desktop instructions](https://modelcontextprotocol.io/docs/develop/connect-local-servers) |
| Antigravity IDE | In the agent panel, open **…** > **MCP Servers** > **Manage MCP Servers** > **View raw config**. Use `~/.gemini/config/mcp_config.json` for your user or `.agents/mcp_config.json` for your workspace. [Antigravity IDE instructions](https://antigravity.google/docs/mcp?tab=ide) |
| Codex CLI and Codex desktop | Add the TOML table to `~/.codex/config.toml` or to `.codex/config.toml` in a trusted project. In the CLI, check `codex mcp list`. In the desktop app, check MCP settings for the project you opened. [Codex MCP settings](https://developers.openai.com/codex/mcp/) |
| Other MCP clients | Use the generated stdio setup, or enter the exact Streamable HTTP URL and add the value from **Copy new token** to the client's private `Authorization` header setting. |

## How the desktop host works

The standalone Avalonia editor and the Windows WPF editor share a local MCP server. It starts disabled. Only one editor per user can host it at a time. The server listens on `127.0.0.1` (default port `48190`). A client using the generated stdio setup starts a second copy of the editor executable in bridge mode. The bridge checks the running editor and profile before each request. Save permission changes in Settings. Creating or revoking a token takes effect immediately.

Avalonia runs world operations against the selected document on the UI thread. Switching documents or changing the selection can invalidate an agent's previous inspection. Ask the agent to inspect again before editing. Finish a pending paste before starting an agent operation.

Agent changes to map layers apply to the current editor session. Two options, `glowMasks` and `buffRadii`, also update your saved preferences. In Avalonia, layer changes you make directly in the editor still save normally.

Profiles live under `TEdit/Mcp` in the user's local application data directory. Windows uses DPAPI for the current user. Linux and macOS use ASP.NET Core Data Protection with a local `keys` directory restricted to the owner (mode `0700`). Keep the key directory private along with the profiles.

Each agent script runs in a separate worker process. Windows enforces a 256 MiB process memory limit with a job object. On Linux and macOS the 256 MiB limit covers the managed heap only. Native memory can increase total usage beyond that limit. All platforms apply the script engine limits and support cancellation. Native Linux and macOS checks for profile storage, bridge connections and worker termination are pending.

## Try an edit

On a backed-up test world, ask your agent to draw a filled 2 × 2 rectangle of stone wall starting at tile (10, 10). Ask it to read those four tiles back. Check the change in TEdit, then choose **Undo** or ask your agent to undo it.

For a script, ask the agent to call `get_script_reference` for the language you want. These examples print wall IDs for three tiles without changing them.

**JavaScript**

```javascript
for (let x = 10; x <= 12; x++) log.print(tile.getWall(x, 10));
```

**Lua**

```lua
for x = 10, 12 do log.print(tile.getWall(x, 10)) end
```

Scripts can also read and change any field you can edit in the **World Properties** panel, using the same names as sidebar scripts. `world.set` returns the value TEdit stored, after the same limits the panel applies. Like edits in the panel, these changes are not part of **Undo**.

```javascript
log.print(world.get('hardMode'));
world.set('hardMode', true);
```

Each drawing or script request returns an operation ID. The agent can use `get_operation` to follow it or `cancel_operation` to stop it. Wait for the final result before asking for another edit. If a script fails or you cancel it, completed changes stay in the open world as one undo step. Use **Undo** to reverse those changes. Review the world and choose **Save** when you want to write it to your world file.

An agent with edit access can also use these commands:

| Tool | What it does |
| --- | --- |
| `save_world` | Saves the open world to its own file and keeps the previous file as a `.TEdit` backup, like **Save**. It can't choose another file. It stops with `save_path_required` if the world has no `.wld` file of its own (a new world, an opened backup or a Windows Phone world), and with `file_changed` if another program changed the file. Save from the editor in those cases. |
| `undo` and `redo` | Move one step through the same history you see in TEdit, including steps you made yourself. The saved file stays as it is until the next save. |

## Troubleshoot a connection or edit

**If the client shows only inspection tools**, check the edit and script permissions in TEdit settings. Save, copy the current setup, and reconnect the client to refresh its tool list.

**If an edit reports a busy or changed world**, let the current operation finish, then ask the agent to inspect the world again. If the client lost a reply, it can retry the identical request with its original IDs to find the operation it already started.

**If a request returns `profile_ledger_full`**, wait a few minutes. Each client profile can start 32 edits, saves, or undo and redo steps in about ten minutes.

**If TEdit restarts or you change its MCP settings**, copy the updated setup from the intended editor window. The address identifies a particular running editor. A client can reconnect to that editor with the same setup.

**If an older client connected without a token**, create a profile and replace its old setup. Keep HTTP tokens out of shared files and chat. To rotate access, revoke the old token in TEdit, create a replacement, and update the client entry.

To disconnect a client, remove its `tedit` entry. To disconnect all clients, turn off the MCP server in TEdit and save.
