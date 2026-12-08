# Build from Source

## Prerequisites

- Windows 10 version 1809 or later, or Windows 11
- Visual Studio with the workloads required for WinUI 3 / Windows App SDK development
- .NET 10 SDK

For environment setup, see the official Microsoft documentation: [Get started with WinUI 3](https://learn.microsoft.com/windows/apps/get-started/start-here?tabs=visual-studio).

## Build and run

1. Clone the repository
2. Open `MemeManager.sln` in Visual Studio
3. Set `MemeManager` as the startup project, then build and run

The solution contains the following projects:

- `MemeManager`: WinUI 3 app shell with Views, ViewModels, tray icon, clipboard, and localization
- `MemeManager.Core`: pure core library with Models, Services, and pure Infrastructure logic; no WinUI / WinRT dependency
- `MemeManager.Core.Tests` / `MemeManager.Tests`: xUnit test projects

## Tests

Run tests from Visual Studio's Test Explorer, or use `dotnet test` on the corresponding test project.

- Pure core logic tests belong in `MemeManager.Core.Tests`
- Tests that depend on ViewModels or WinUI types belong in `MemeManager.Tests`

## Documentation site

The documentation site lives in `docs/wiki` and is built with Rspress. [Vite+](https://viteplus.dev/) (`vp`) is recommended; CI also uses `vp`:

```bash
cd docs/wiki
vp i
vp run dev
```

Build the static site:

```bash
vp run build
```

Preview the production build:

```bash
vp run preview
```

If Vite+ is not available, use the equivalent pnpm commands: `pnpm install`, `pnpm dev`, `pnpm build`, `pnpm preview`.

The output directory is `docs/wiki/dist`.

## Internationalization

App languages are driven by the resource files under `MemeManager/Strings/`. See:

- [Strings/README.zh-CN.md](https://github.com/shuiping233/MemeManager/blob/main/MemeManager/Strings/README.zh-CN.md)
- [Strings/README.md](https://github.com/shuiping233/MemeManager/blob/main/MemeManager/Strings/README.md)

## Repository

- GitHub: <https://github.com/shuiping233/MemeManager>
- Issues: <https://github.com/shuiping233/MemeManager/issues>
