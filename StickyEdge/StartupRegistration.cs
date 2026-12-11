using System;
using System.IO;
using System.Security;
using Microsoft.Win32;

namespace StickyEdge
{
    public static class StartupRegistration
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ApprovalKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
        private const string ValueName = "StickyEdge";

        private static object? ReadValue(RegistryKey? key) =>
            key?.GetValue(ValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);

        private static string RunCommand(string executablePath) => $"\"{executablePath}\"";

        public static string? UpdatedCommand(object? registeredValue, string executablePath)
        {
            string command = RunCommand(executablePath);
            if (registeredValue is not string registered || string.IsNullOrWhiteSpace(registered) || registered == command)
                return null;

            var registeredPath = Environment.ExpandEnvironmentVariables(registered.Trim().Trim('"'));
            return File.Exists(registeredPath) ? null : command;
        }

        public static bool IsEnabled(object? registeredValue, object? approvalValue) =>
            registeredValue != null && !(approvalValue is byte[] { Length: > 0 } bytes && (bytes[0] & 1) != 0);

        internal static bool? ReadEnabled()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey);
                using var approval = Registry.CurrentUser.OpenSubKey(ApprovalKey);
                return IsEnabled(ReadValue(key), ReadValue(approval));
            }
            catch (Exception ex) when (IsRegistryFailure(ex)) { return null; }
        }

        internal static bool TrySetEnabled(string executablePath, bool enabled)
        {
            try
            {
                if (enabled)
                {
                    using var key = Registry.CurrentUser.CreateSubKey(RunKey);
                    if (key == null) return false;
                    // The user turned it on from this copy, so this copy is the one to start.
                    key.SetValue(ValueName, RunCommand(executablePath), RegistryValueKind.String);
                    using var approval = Registry.CurrentUser.OpenSubKey(ApprovalKey, writable: true);
                    approval?.DeleteValue(ValueName, throwOnMissingValue: false);
                }
                else
                {
                    using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
                    key?.DeleteValue(ValueName, throwOnMissingValue: false);
                }
                return true;
            }
            catch (Exception ex) when (IsRegistryFailure(ex)) { return false; }
        }

        internal static void RefreshExisting(string executablePath)
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
                if (key != null && UpdatedCommand(ReadValue(key), executablePath) is { } command)
                    key.SetValue(ValueName, command, RegistryValueKind.String);
            }
            catch (Exception ex) when (IsRegistryFailure(ex)) { }
        }

        private static bool IsRegistryFailure(Exception ex) =>
            ex is IOException or UnauthorizedAccessException or SecurityException;
    }
}
