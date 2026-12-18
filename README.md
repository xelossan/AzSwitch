# AzSwitch

Switches the Azure CLI between accounts, tenants and subscriptions from the Windows notification
area, and shows at a glance which context `az` is in and whether its sign-in still works.

The Azure CLI keeps every account you sign in with in one profile; only one entry is the default,
and that one is used by `az`, `az devops` / `az boards`, `AzureCliCredential` and
`DefaultAzureCredential` in local development, Terraform and the like. AzSwitch makes changing that
default a single click, and checks in the background which account × tenant sessions are still alive.

## Running

Download a build from [Releases](https://github.com/xelossan/AzSwitch/releases):

- `AzSwitch-setup-x64.exe` — installer: adds a Start menu shortcut, starting with Windows and an
  uninstaller, installs for the current user without administrator rights. Needs the
  [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0).
- `AzSwitch-win-x64.exe` — portable, a single file that needs nothing installed,
- `AzSwitch-win-x64-needs-dotnet10.exe` — portable, small, needs the .NET 10 Desktop Runtime.

Installing through winget from a self-hosted source is described in
[deploy/winget-source](deploy/winget-source/README.md).

Or build it yourself:

```powershell
dotnet publish src/AzSwitch -c Release -o publish
publish\AzSwitch.exe
```

It needs the [Azure CLI](https://learn.microsoft.com/cli/azure/install-azure-cli) (`az`) on `PATH`.

## Usage

- **Click** the tray icon: a panel by the taskbar.
  - At the top, the current context: tenant, account, a subscription picker and the session's
    state, with **Sign in** when it needs one.
  - Under it every account × tenant pair. A click switches to it, at the subscription last used
    there; **⋯** picks a specific subscription, signs in again, opens the Azure Portal in that
    tenant, copies the tenant ID or signs the account out.
  - **+** signs in to a tenant: `az login --tenant <domain> --allow-no-subscriptions` in a console.
- **Right-click** the icon (or **⋯** in the panel's header): the tray icon's style, aliases and
  colors, starting with Windows.
- **Tray icon:** AzSwitch's own icon, or the current tenant's badge (its letters on its color).
  Either way a dot in its corner tells the session's state: green signed in, red sign-in needed.
  The tooltip names the tenant, account and subscription.
- `AzSwitch.exe --open` opens the panel straight away, e.g. from a shortcut with a hotkey.

Switching in a terminal (`az account set`, `az login`) shows in the icon at once.

## Aliases and colors

Tenant names and domains are looked up from Azure the first time a session is checked and kept in
`%APPDATA%\AzSwitch\settings.json`. To make a tenant easier to spot, give it your own name, badge
letters or color there (right-click → *Aliases and colors*):

```json
"Tenants": {
  "00000000-0000-0000-0000-000000000000": { "Alias": "Client", "Badge": "CL", "Color": "#A4262C" }
}
```

Tenants without a color of their own get different colors from a fixed palette, the same every run.

## How it works

- **Switching** sets `isDefault` in `~/.azure/azureProfile.json` (`AZURE_CONFIG_DIR` is respected) —
  what `az account set` does, but at once and exactly: the same subscription can be listed once
  for every account that sees it, and AzSwitch picks the entry by subscription, account and tenant.
  The rest of the file is kept as it is.
- **Session checks** run `az account get-access-token` for one subscription of every account ×
  tenant pair: at start-up, every 15 minutes, after a switch and when the panel opens (if a check is
  older than 5 minutes). A failure means the refresh token is gone and `az login` is needed.
- Visual Studio and VS Code have their own sign-ins; AzSwitch does not change those.

## Layout

- `src/AzSwitch.Core` — the Azure CLI profile, settings, tenant labels and colors; no Windows dependencies.
- `src/AzSwitch` — the WPF application: tray icon, panel, `az` calls.
- `tests/AzSwitch.Tests` — `dotnet test`.
- `installer` — the Inno Setup script; `deploy/winget-source` — the winget manifest; `tools/make-icon.ps1` — the icon.
