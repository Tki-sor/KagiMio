using System.Runtime.InteropServices;

namespace KagiMio.Desktop.Services.Autofill;

/// <summary>
/// Safe pre-write re-verification and direct field writer for verified standard Win32/UIA targets.
/// Strictly refuses unverified third-party apps (QQ, WeChat, Steam), self-process targets,
/// non-DirectFill contexts, and foreground mismatches. Never sends Enter or submits login forms.
/// </summary>
public sealed class WindowsDirectFieldWriter
{
    private readonly int _ownProcessId;

    public WindowsDirectFieldWriter(int? ownProcessId = null)
    {
        _ownProcessId = ownProcessId ?? Environment.ProcessId;
    }

    /// <summary>
    /// Validates static security redlines before touching any native handle or UIA provider.
    /// </summary>
    public AutofillFillResult? ValidateTargetForDirectWrite(
        AutofillTargetContext? target,
        bool hasUsername,
        bool hasPassword)
    {
        if (target is null)
        {
            return AutofillFillResult.Failure(
                AutofillExecutionMode.ManualOnly,
                "missing_target",
                "No active autofill target context.");
        }

        if (WindowsLoginTargetDetector.IsWriteBlockedProcess(target.ProcessName))
        {
            return AutofillFillResult.Failure(
                AutofillExecutionMode.ProtectedCopyAssist,
                "unverified_app_blocked",
                "Direct write is blocked for unverified third-party applications; use Protected Copy Assist.");
        }

        if (target.ExecutionMode != AutofillExecutionMode.DirectFill)
        {
            return AutofillFillResult.Failure(
                target.ExecutionMode,
                "mode_not_direct_fill",
                "Target is not authorized for direct fill.");
        }

        if (target.ProcessId <= 0 || target.ProcessId == _ownProcessId)
        {
            return AutofillFillResult.Failure(
                AutofillExecutionMode.ManualOnly,
                "self_process_blocked",
                "Direct fill cannot target KagiMio's own process or an invalid PID.");
        }

        if (target.RootHwnd == 0)
        {
            return AutofillFillResult.Failure(
                target.ExecutionMode,
                "invalid_target_hwnd",
                "Target window handle is invalid.");
        }

        if (!hasUsername && !hasPassword)
        {
            return AutofillFillResult.Failure(
                target.ExecutionMode,
                "empty_payload",
                "No username or password was supplied for autofill.");
        }

        return null;
    }

    /// <summary>
    /// Re-verifies foreground root HWND, PID, and writable controls immediately before writing
    /// username and then password (never Enter). Always zeroizes <paramref name="username"/> and
    /// <paramref name="password"/> in <c>finally</c>.
    /// </summary>
    public async Task<AutofillFillResult> ExecuteDirectFillAsync(
        AutofillTargetContext target,
        char[]? username,
        char[]? password,
        CancellationToken ct = default)
    {
        try
        {
            bool hasUsername = username is { Length: > 0 };
            bool hasPassword = password is { Length: > 0 };

            AutofillFillResult? validationFailure = ValidateTargetForDirectWrite(target, hasUsername, hasPassword);
            if (validationFailure is not null)
            {
                return validationFailure;
            }

            if (!OperatingSystem.IsWindows())
            {
                return AutofillFillResult.Failure(
                    AutofillExecutionMode.ManualOnly,
                    "unsupported_platform",
                    "Direct fill is only supported on Windows.");
            }

            if (ct.IsCancellationRequested)
            {
                return AutofillFillResult.Failure(
                    target.ExecutionMode,
                    "cancelled",
                    "Autofill operation was cancelled.");
            }

            // Copy into local transient buffers owned by the STA worker so caller arrays are zeroized
            // immediately even if the STA operation completes asynchronously.
            char[]? userCopy = hasUsername ? (char[])username!.Clone() : null;
            char[]? passCopy = hasPassword ? (char[])password!.Clone() : null;

            return await RunOnStaThreadAsync(
                () => ExecuteDirectFillOnSta(target, userCopy, passCopy, ct),
                ct).ConfigureAwait(false);
        }
        finally
        {
            NullDesktopAutofillService.ZeroizeChars(username);
            NullDesktopAutofillService.ZeroizeChars(password);
        }
    }

    private AutofillFillResult ExecuteDirectFillOnSta(
        AutofillTargetContext target,
        char[]? username,
        char[]? password,
        CancellationToken ct)
    {
        WindowsNativeBridge.IUiaClient? uia = null;
        WindowsNativeBridge.IUiaElement? rootNode = null;

        try
        {
            if (ct.IsCancellationRequested)
            {
                return AutofillFillResult.Failure(target.ExecutionMode, "cancelled", "Autofill cancelled.");
            }

            // Step 1: Pre-write foreground + PID + process identity verification.
            if (!WindowsNativeBridge.IsForegroundRootStable(target.RootHwnd, target.ProcessId, target.ProcessName))
            {
                return AutofillFillResult.Failure(
                    target.ExecutionMode,
                    "foreground_mismatch",
                    "Target window is no longer the active foreground window.");
            }

            uia = WindowsNativeBridge.CreateUiaClient();
            if (uia is null)
            {
                return AutofillFillResult.Failure(
                    target.ExecutionMode,
                    "uia_unavailable",
                    "Windows UI Automation client could not be initialized.");
            }

            rootNode = uia.ElementFromHandle(target.RootHwnd);
            if (rootNode is null)
            {
                return AutofillFillResult.Failure(
                    target.ExecutionMode,
                    "target_root_unavailable",
                    "Target root window is no longer accessible.");
            }

            if (!WindowsNativeBridge.TryToInt(
                    rootNode.GetCurrentPropertyValueEx(WindowsNativeBridge.PropProcessId, true),
                    out int rootPid) ||
                rootPid != target.ProcessId)
            {
                return AutofillFillResult.Failure(
                    target.ExecutionMode,
                    "pid_mismatch",
                    "Target process ID changed before write.");
            }

            // Step 2: Re-discover writable account & password Edit elements under target root HWND.
            var discovered = DiscoverWritableLoginFields(uia, rootNode, target);
            if (!discovered.Valid)
            {
                return AutofillFillResult.Failure(
                    target.ExecutionMode,
                    discovered.FailureCode ?? "target_controls_changed",
                    discovered.FailureMessage ?? "Target login controls could not be re-verified.");
            }

            // Step 3: Write username first (never Enter).
            if (username is { Length: > 0 })
            {
                if (ct.IsCancellationRequested ||
                    !WindowsNativeBridge.IsForegroundRootStable(target.RootHwnd, target.ProcessId, target.ProcessName))
                {
                    return AutofillFillResult.Failure(
                        target.ExecutionMode,
                        "foreground_changed_mid_fill",
                        "Foreground window changed before writing username.");
                }

                if (discovered.AccountElement is null)
                {
                    return AutofillFillResult.Failure(
                        target.ExecutionMode,
                        "account_field_missing",
                        "Verified writable account field was not found.");
                }

                if (!WriteVerifiedField(discovered.AccountElement, target.ProcessId, expectPassword: false, username))
                {
                    return AutofillFillResult.Failure(
                        target.ExecutionMode,
                        "account_write_failed",
                        "Failed to write username into verified control.");
                }
            }

            // Step 4: Re-verify foreground stability & write password (never Enter).
            if (password is { Length: > 0 })
            {
                if (ct.IsCancellationRequested ||
                    !WindowsNativeBridge.IsForegroundRootStable(target.RootHwnd, target.ProcessId, target.ProcessName))
                {
                    return AutofillFillResult.Failure(
                        target.ExecutionMode,
                        "foreground_changed_mid_fill",
                        "Foreground window changed before writing password; aborted.");
                }

                if (discovered.PasswordElement is null)
                {
                    return AutofillFillResult.Failure(
                        target.ExecutionMode,
                        "password_field_missing",
                        "Verified writable password field was not found.");
                }

                // Re-confirm password element is still enabled, visible, and marked IsPassword == true right before write.
                bool stillEnabled =
                    discovered.PasswordElement.GetCurrentPropertyValueEx(WindowsNativeBridge.PropIsEnabled, true) as bool? == true;
                bool stillVisible =
                    discovered.PasswordElement.GetCurrentPropertyValueEx(WindowsNativeBridge.PropIsOffscreen, true) as bool? == false;
                bool stillPassword =
                    discovered.PasswordElement.GetCurrentPropertyValueEx(WindowsNativeBridge.PropIsPassword, true) as bool? == true;
                bool stillReadOnly = WindowsNativeBridge.IsElementReadOnly(discovered.PasswordElement);

                if (!stillEnabled || !stillVisible || !stillPassword || stillReadOnly)
                {
                    return AutofillFillResult.Failure(
                        target.ExecutionMode,
                        "password_control_not_writable",
                        "Password field is no longer enabled, visible, and writable.");
                }

                if (!WriteVerifiedField(discovered.PasswordElement, target.ProcessId, expectPassword: true, password))
                {
                    return AutofillFillResult.Failure(
                        target.ExecutionMode,
                        "password_write_failed",
                        "Failed to write password into verified control.");
                }
            }

            return AutofillFillResult.Success(AutofillExecutionMode.DirectFill);
        }
        catch (OperationCanceledException)
        {
            return AutofillFillResult.Failure(target.ExecutionMode, "cancelled", "Autofill operation was cancelled.");
        }
        catch
        {
            return AutofillFillResult.Failure(
                target.ExecutionMode,
                "direct_write_error",
                "Direct autofill failed safely without modifying external state.");
        }
        finally
        {
            NullDesktopAutofillService.ZeroizeChars(username);
            NullDesktopAutofillService.ZeroizeChars(password);
            WindowsNativeBridge.ReleaseComObjectSafe(rootNode);
            WindowsNativeBridge.ReleaseComObjectSafe(uia);
        }
    }

    private sealed record DiscoveredLoginFields(
        bool Valid,
        WindowsNativeBridge.IUiaElement? AccountElement,
        WindowsNativeBridge.IUiaElement? PasswordElement,
        string? FailureCode,
        string? FailureMessage);

    private static DiscoveredLoginFields DiscoverWritableLoginFields(
        WindowsNativeBridge.IUiaClient uia,
        WindowsNativeBridge.IUiaElement rootNode,
        AutofillTargetContext target)
    {
        WindowsNativeBridge.IUiaCondition ctrlCond = uia.ControlViewCondition();
        WindowsNativeBridge.IUiaCondition editCond = uia.CreatePropertyCondition(
            WindowsNativeBridge.PropControlType,
            WindowsNativeBridge.ControlTypeEdit);
        WindowsNativeBridge.IUiaCacheRequest cache = WindowsNativeBridge.BuildStandardCache(uia, ctrlCond);

        WindowsNativeBridge.IUiaElementArray? edits = rootNode.FindAllBuildCache(
            WindowsNativeBridge.TreeScopeSubtree,
            uia.CreateAndCondition(ctrlCond, editCond),
            cache);

        int count = edits?.Length() ?? 0;
        if (count == 0 || count > 2048)
        {
            return new DiscoveredLoginFields(
                false,
                null,
                null,
                "no_writable_edits",
                "No verified editable controls were found in target window.");
        }

        var passwordEdits = new List<WindowsNativeBridge.IUiaElement>(2);
        var accountEdits = new List<WindowsNativeBridge.IUiaElement>(4);
        bool signatureMatched = string.IsNullOrEmpty(target.ControlRuntimeSignature);

        for (int i = 0; i < count; i++)
        {
            WindowsNativeBridge.IUiaElement node = edits!.GetElement(i);
            if (!WindowsNativeBridge.TryToInt(
                    node.GetCachedPropertyValueEx(WindowsNativeBridge.PropProcessId, true),
                    out int pid) ||
                pid != target.ProcessId)
            {
                continue;
            }

            bool enabled = node.GetCachedPropertyValueEx(WindowsNativeBridge.PropIsEnabled, true) as bool? == true;
            bool visible = node.GetCachedPropertyValueEx(WindowsNativeBridge.PropIsOffscreen, true) as bool? == false;
            bool focusable = node.GetCachedPropertyValueEx(WindowsNativeBridge.PropIsKeyboardFocusable, true) as bool? == true;
            if (!enabled || !visible || !focusable)
            {
                continue;
            }

            if (WindowsNativeBridge.IsElementReadOnly(node))
            {
                continue;
            }

            bool isPassword = node.GetCachedPropertyValueEx(WindowsNativeBridge.PropIsPassword, true) as bool? == true;
            if (isPassword)
            {
                passwordEdits.Add(node);
            }
            else
            {
                accountEdits.Add(node);
            }

            if (!signatureMatched)
            {
                nint nodeHwnd = 0;
                if (WindowsNativeBridge.TryToInt(
                        node.GetCachedPropertyValueEx(WindowsNativeBridge.PropNativeWindowHandle, true),
                        out int hwndInt) &&
                    hwndInt != 0)
                {
                    nodeHwnd = new nint(hwndInt);
                }

                int[]? runtimeId = null;
                try
                {
                    runtimeId = node.GetRuntimeId();
                }
                catch
                {
                    // Ignore runtime id error.
                }

                string sig = WindowsNativeBridge.ComputeRuntimeSignature(
                    target.ProcessId,
                    target.RootHwnd,
                    nodeHwnd,
                    WindowsNativeBridge.ControlTypeEdit,
                    runtimeId);

                if (string.Equals(sig, target.ControlRuntimeSignature, StringComparison.Ordinal) ||
                    (target.FocusHwnd != 0 && nodeHwnd == target.FocusHwnd))
                {
                    signatureMatched = true;
                }
            }
        }

        if (!signatureMatched)
        {
            return new DiscoveredLoginFields(
                false,
                null,
                null,
                "control_signature_mismatch",
                "Focused login control changed before write.");
        }

        if (passwordEdits.Count != 1)
        {
            return new DiscoveredLoginFields(
                false,
                null,
                null,
                "password_field_ambiguous",
                "Target window does not contain a unique writable password field.");
        }

        WindowsNativeBridge.IUiaElement? selectedAccount = null;
        if (accountEdits.Count == 1)
        {
            selectedAccount = accountEdits[0];
        }
        else if (accountEdits.Count > 1)
        {
            // Prefer the account edit that matches the originally focused control signature/HWND if focused on Account.
            foreach (WindowsNativeBridge.IUiaElement candidate in accountEdits)
            {
                if (candidate.GetCurrentPropertyValueEx(WindowsNativeBridge.PropHasKeyboardFocus, true) as bool? == true)
                {
                    selectedAccount = candidate;
                    break;
                }
            }
        }

        return new DiscoveredLoginFields(true, selectedAccount, passwordEdits[0], null, null);
    }

    private static bool WriteVerifiedField(
        WindowsNativeBridge.IUiaElement element,
        int expectedPid,
        bool expectPassword,
        char[] secret)
    {
        if (WindowsNativeBridge.TrySetUiaValueZeroized(element, secret))
        {
            return true;
        }

        if (WindowsNativeBridge.TryToInt(
                element.GetCurrentPropertyValueEx(WindowsNativeBridge.PropNativeWindowHandle, true),
                out int hwndVal) &&
            hwndVal != 0)
        {
            return WindowsNativeBridge.TrySetWin32EditTextZeroized(
                new nint(hwndVal),
                expectedPid,
                expectPassword,
                secret);
        }

        return false;
    }

    private static Task<T> RunOnStaThreadAsync<T>(Func<T> action, CancellationToken ct)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                if (ct.IsCancellationRequested)
                {
                    tcs.TrySetCanceled(ct);
                    return;
                }

                T result = action();
                tcs.TrySetResult(result);
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        })
        {
            IsBackground = true,
            Name = "KagiMio-AutofillWriter"
        };

        if (OperatingSystem.IsWindows())
        {
            thread.SetApartmentState(ApartmentState.STA);
        }

        thread.Start();
        return tcs.Task;
    }
}
