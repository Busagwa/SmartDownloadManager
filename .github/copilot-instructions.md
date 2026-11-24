# Copilot Instructions

## General Guidelines
- Always produce complete implementations.
- Always produce compilable code.
- Preserve existing architecture.
- Use async/await correctly.
- Use file-scoped namespaces.
- Use nullable reference types.
- Use 4-space indentation.
- Use braces on new lines.
- Use _camelCase for private fields.
- Use Async suffix for async methods.
- For all Git operations in this workspace, use the explicit Visual Studio-bundled Git executable at `C:\Program Files\Microsoft Visual Studio\18\Community\Common7\IDE\CommonExtensions\Microsoft\TeamFoundation\Team Explorer\Git\cmd\git.exe` instead of relying on PATH.

## Project Memory
- Read PROJECT_CONTEXT.md before making major architectural changes.
- Keep verification status aligned with the verification checklist.
- Consolidate finalized Phase 4B protocol details under a dedicated Phase 4B Architecture section when Phase 4B implementation begins.

## UI Rules
- All UI actions go through DownloadCoordinator.
- Do not call DownloadManager directly from windows.
- Do not call DownloadRepository directly from windows.
- Do not manipulate ObservableCollection from worker threads.
- Marshal UI updates through Dispatcher when required.

## Database Rules
- All SQLite access goes through DownloadRepository.
- Preserve existing schema.
- Any new schema changes must be additive migrations only.

## Download Engine Rules
- Keep DownloadJob hot path allocation-free.
- Use ArrayPool where appropriate.
- Do not raise PropertyChanged on every download chunk.
- Preserve segmented download architecture.
- Preserve pause/resume behavior.
- Preserve adaptive segment scaling.

## HTTP Rules
- Do not enable auto-decompression.
- Preserve byte-range compatibility.
- Preserve ETag validation.
- Preserve resume logic.

## Process Rules
- Use ProcessStartInfo.ArgumentList.
- Never build command strings manually.
- Always kill child process trees during cancellation.

## Security Rules
- Never log cookies.
- Never log authentication tokens.
- Never log user secrets.

## External Tools
- yt-dlp
- FFmpeg
- Microsoft.Data.Sqlite
- WPF-UI (Lepoco)
- Do not replace existing tools unless explicitly instructed.

## Never
- Never add MVVM toolkits.
- Never add new NuGet packages without asking.
- Never leave TODO placeholders.
- Never return partial implementations.
- Never block the UI thread using:
  - .Wait()
  - .Result
  - GetAwaiter().GetResult()