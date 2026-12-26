# Contributing to OpenDevTools.Avalonia

Thank you for your interest in contributing to **OpenDevTools.Avalonia**.

## Prerequisites

- .NET SDKs for `net8.0`, `net10.0`, and `net11.0`
- Avalonia 12+ compatible environment

## Build & Test

```powershell
dotnet build src/OpenDevTools.Avalonia.csproj -c Release
dotnet test tests/OpenDevTools.Avalonia.Tests/OpenDevTools.Avalonia.Tests.csproj -c Release
```

## Code Conventions

- **C# language features**: Match the repository's configured preview `LangVersion` and nullable settings.
- **No null-forgiving operator (`!`) in `src/`**: Use explicit null checks or pattern matching instead.
- **Minimal public API**: Keep helper and implementation types `internal` unless they are part of the intentional public contract.
- **Encoding & line endings**: Use UTF-8 without BOM and CRLF line endings.
- **UI/UX restraint**: Keep layouts structurally stable and consistent across both Light and Dark themes. Attach screenshots for non-trivial UI changes.

## Commit & Pull Request Guidelines

- Use clear, scoped Conventional Commits (for example `fix(inspection): ...`, `feat(console): ...`, `docs(github): ...`).
- Keep PRs focused on a single concern and describe the test results in the PR template.

---

# 参与贡献 OpenDevTools.Avalonia

感谢你对 **OpenDevTools.Avalonia** 的关注与支持。

## 环境要求

- 安装 `net8.0`、`net10.0` 与 `net11.0` 对应的 .NET SDK
- 支持 Avalonia 12+ 的开发环境

## 构建与测试

```powershell
dotnet build src/OpenDevTools.Avalonia.csproj -c Release
dotnet test tests/OpenDevTools.Avalonia.Tests/OpenDevTools.Avalonia.Tests.csproj -c Release
```

## 代码规范

- **C# 语言特性**：遵循仓库配置的 `LangVersion` 与可空性设置。
- **`src/` 中禁用 `!` 空值宽容运算符**：请使用显式空检查或模式匹配。
- **最小化公共 API**：非对外契约的辅助类型和实现类型请保持 `internal`。
- **编码与换行符**：统一使用无 BOM 的 UTF-8 编码与 CRLF 换行。
- **UI/UX 克制一致**：保证布局结构稳定，并同时兼顾浅色与深色主题。涉及明显 UI 改动时请附上截图。

## 提交与 PR 规范

- 使用清晰的约定式提交信息（例如 `fix(inspection): ...`、`feat(console): ...`、`docs(github): ...`）。
- 每个 PR 尽量聚焦于单一主题，并在 PR 模板中说明测试验证结果。
