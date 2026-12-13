# Why did the earlier shared extraction dialog fail?

Research for issue #28 (map #26). Sources are local: git history, the current code, and GitHub issues and PRs.
Each claim is labelled **[code]** (read in a file at a named commit), **[history]** (stated in a commit message or visible in the commit graph) or **[inference]** (my reading, not stated anywhere).

## Short answer

- The shared dialog was the first design, not a later experiment. **[history]** `bc0d773` (2026-05-05) already had one dialog with one card per operation, reused across calls.
- It failed because the dialog closes itself, and disposes its cancellation source, as soon as every operation it knows about is done. **[code]** Anyone who registers work after that moment hits a dead dialog.
- The grader's two memories are both real symptoms of that one cause. **[inference]**
  - "Separate dialogs still appearing": the old `ZipFileHandler` quietly created a new dialog when the shared one was not visible.
  - "Extraction breaking": a closed dialog threw `ObjectDisposedException` from `AddOperation`, and the later guard turned that into a `CancellationToken.None` token that callers read as "stop".
- The cause is still in today's code. It is only hidden because each student gets its own dialog and `PrepareAsync` registers all of a student's operations before extracting any (PR #23). **[code]** A dialog shared across students would hit it again.
- The "reverted MVVM merge" (`f59b02e`, `ab61c4f`) has nothing to do with the dialog. **[history]** It was a git merge mistake, explained below.

## Timeline

| Commit | Date | What it did to the dialog |
| --- | --- | --- |
| `bc0d773` | 2026-05-05 | First version. Shared dialog, self-closing, with a fallback that opens a new one. |
| `77011a0` | 2026-06-04 | MVVM refactor. Adds `IExtractionProgress`. One dialog per student, made by a factory. |
| `b9e94e1` | 2026-09-21 | Guards against a disposed dialog. Adds `_isDisposed` and the `CancellationToken.None` convention. |
| `f59b02e`, `acc9f16`, `ab61c4f` | 2026-09-21 | Merge accident and its repair. No dialog design change. |
| `2824ef4` | 2026-10-23 | `Submissions.PrepareAsync` replaces `ZipFileHandler`. Dialog code unchanged. |
| `0c707c3` (PR #23) | 2026-12-10 | Registers every attempt's operation before extracting any. |

## What the earlier design was (`bc0d773`, still the same in `4ef3e38`)

All **[code]** unless noted.

- `MainWindow` held one `_progressDialog` field. `GetOrCreateProgressDialog()` returned it if it was visible, otherwise created, showed and stored a new one (`MainWindow.xaml.cs`).
- Selecting a student ran `ExtractZipFilesInFolderWithProgressAsync(folder, progressDialog)` once per `submission_*` folder, one after another. Each call added one card. The selection handler was async, so a second click while the first student was still unzipping would reuse the same dialog. **[inference]** for the second click; the field reuse is code.
- `ExtractionProgressDialog` kept a dictionary of operations and one `_globalCts`. Each operation got a linked token source.
- `CompleteOperation` closed the window when every known operation was complete or cancelled. The per-card cancel button did the same.
- `Closing` was cancelled while any operation was active. Otherwise it called `_globalCts.Cancel()` then `_globalCts.Dispose()`.
- `ZipFileHandler` had this fallback: if the dialog it was given was not visible, it built a brand new dialog and showed it. The new dialog was a local variable. It was never stored in `_progressDialog`, and it had no `Closed` handler.

## What failed

### 1. Separate dialogs still appeared (code in `bc0d773`)

Step by step for one student with two `submission_*` folders:

1. Folder 1 registers its one operation and extracts.
2. `CompleteOperation` sees that every known operation is done and calls `Close()`.
3. Folder 2's call receives the closed dialog. `IsVisible` is false, so `ZipFileHandler` builds and shows a second dialog.

So the grader saw a new window per attempt folder even though the code meant to share one. **[inference]** that this is what they saw; the fallback and the self-close are both in the code. The orphaned dialog was not tracked by `MainWindow`, so `MainWindow`'s own close call could not reach it. **[code]**

### 2. Extraction broke on a closed dialog (`b9e94e1`)

- The commit message says closing the dialog during extraction "could throw ObjectDisposedException from the dialog's CancellationTokenSource, or leave ZipFileHandler polling a token that no longer represents a live operation." **[history]**
- In the code, `Closing` disposes `_globalCts`, and the next `AddOperation` calls `CreateLinkedTokenSource(_globalCts.Token)`, which throws on a disposed source. **[code]**
- The fix made a closed or cancelled dialog return `new ExtractionOperationToken(CancellationToken.None)` and made the caller exit quietly on `None`. **[code]**
- This failure did not need a dialog shared across students. After `77011a0`, one student's dialog was shared across that student's `submission_*` folders, and the same self-close hit folder 2. `b9e94e1` sits directly on top of `77011a0`. **[history]**

### 3. The guard hid the problem and it surfaced as lost data (PR #23, `0c707c3`)

- The message says the dialog "closed itself once the first attempt finished, so later attempts were skipped and then deleted." **[history]**
- Mechanism: later operations got `None`, `ExtractZipsAsync` returned without unzipping, and `KeepLatestAttempts` then removed the older attempt folders, which were still zipped. **[code]** (`Submissions.cs`)
- The test double `SelfClosingProgress` in `SubmissionsTests.cs` reproduces exactly this: it closes when its open set empties, then hands out `None`. **[code]**

### 4. "Cancel all" also poisons a shared dialog (code)

`CancelAllButton_Click` cancels `_globalCts` and closes. After that, `AddOperation` returns `None` for any later caller. In a dialog shared by many students, one Cancel all would silently skip every later student's extraction. **[inference]** from the code; no commit reports it as a bug.

## Not the cause

- `f59b02e` reverts PR #1. `acc9f16` then merged `mvvm-refactor` and silently dropped the MVVM and reschedule files, because the revert had moved master's tree back past the common ancestor. `ab61c4f` restored them. **[history]** (the `ab61c4f` commit message says this directly.) The only dialog change in that sequence is the `b9e94e1` guard. The abandoned shared dialog is not in that story.

## Does the cause still exist today?

Yes, in the dialog. **[code]** at `HEAD` (`8be3993`):

- `CompleteOperation` still calls `Close()` when all known operations are done (`ExtractionProgressDialogue.xaml.cs`).
- `Closing` still cancels and disposes `_globalCts` and sets `_isDisposed`.
- `AddOperation` on a closed or cancelled dialog still returns `CancellationToken.None`.
- `Submissions.ExtractZipsAsync` still treats `None` as "stop quietly".
- `IExtractionProgress` exposes `IsVisible` and `Close()` but no way to say "no more operations are coming".

What hides it today:

- `MainWindow.CreateProgressDialog` makes a new dialog per call, and `PrepareAsync` calls it once per student. **[code]** So dialogs are never shared across students.
- `PrepareAsync` registers every attempt's operation before extracting any, so the dialog cannot see "all done" mid-student. **[code]**
- `PrepareAsync` ends with `progress.Close()` while visible. With a shared dialog, that call would also need to stop closing it. **[inference]**

For a shared dialog across students, the same trap returns: student B's operations arrive after student A's finished, the dialog has closed, and B gets `None` and is skipped. If `KeepLatestAttempts` still runs after a skipped extraction, B's older attempts are deleted. That is the bug tracked in issue #25. **[inference]**

## Implications for the design (inference)

- The dialog must not decide on its own that the work is over. Whoever owns the set of extractions should say when it is done, or the dialog should close only after a grace period with nothing registered.
- `None` should not mean both "closed" and "not cancelled". A skipped extraction should be reported as a result the caller can see, so `KeepLatestAttempts` never deletes an attempt that was not unzipped. This ties to issue #25.
- Cancel all should cancel the extractions running now, not poison later ones. The dialog should be able to take new operations after a Cancel all.
- The logic belongs behind `IExtractionProgress` so it can be tested with a fake. The existing `SelfClosingProgress` fake shows the shape of the failure to reproduce.

## Gaps

- No commit message, issue or PR records why the shared dialog was dropped at `77011a0`. The message only says "created by factory in MainWindow". The reasons above are read from the code. The grader's memory of "going back and forth" may also cover uncommitted attempts that are not in history.
- I did not run the app. All findings come from reading code and history.
