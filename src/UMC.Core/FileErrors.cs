// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

namespace UMC.Core;

/// <summary>Частые причины, по которым файл не записался: .NET отличает их только по коду ошибки системы.</summary>
public static class FileErrors
{
    // ERROR_DISK_FULL и ERROR_HANDLE_DISK_FULL в Windows, ENOSPC в Linux.
    public static bool IsDiskFull(Exception error) =>
        error is IOException { HResult: unchecked((int)0x80070070) or unchecked((int)0x80070027) or 28 };

    // ERROR_SHARING_VIOLATION и ERROR_LOCK_VIOLATION.
    public static bool IsBusy(Exception error) =>
        error is IOException { HResult: unchecked((int)0x80070020) or unchecked((int)0x80070021) };
}
