using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using static WheelConvt.Native.Sandbox.SandboxMethods;

namespace WheelConvt.Native.Sandbox;

/// <summary>
/// A named AppContainer (created on first use, per user, no admin needed). Processes started in it
/// get no capabilities: no network, no access to the user's files, low integrity.
/// </summary>
public sealed class AppContainerProfile
{
    public const string DefaultName = "WheelConvt.Worker";

    private AppContainerProfile(string name, string sid, string folder)
    {
        Name = name;
        Sid = sid;
        FolderPath = folder;
    }

    public string Name { get; }

    /// <summary>The AppContainer's package SID (S-1-15-2-…).</summary>
    public string Sid { get; }

    /// <summary>The container's own writable folder; its Temp is used by the worker.</summary>
    public string FolderPath { get; }

    public static AppContainerProfile CreateOrOpen(string name = DefaultName)
    {
        // Windows' profile creation is not safe when two threads or processes create the same new
        // profile at once (fails with "file not found" / "registry key marked for deletion"), e.g. the
        // app and --self-test starting together on a fresh PC. Serialise it across processes.
        using var mutex = new Mutex(initiallyOwned: false, @"Local\WheelConvt.AppContainerProfile." + name);
        try
        {
            mutex.WaitOne();
        }
        catch (AbandonedMutexException)
        {
            // A process died while holding the lock; we own it now and creation is idempotent.
        }

        try
        {
            return CreateOrOpenLocked(name);
        }
        finally
        {
            mutex.ReleaseMutex();
        }
    }

    private static AppContainerProfile CreateOrOpenLocked(string name)
    {
        var hr = CreateAppContainerProfile(name, "WheelConvt worker", "Sandbox for decoding untrusted images.", 0, 0, out var sidPtr);
        if (hr == HRESULT_ALREADY_EXISTS)
        {
            hr = DeriveAppContainerSidFromAppContainerName(name, out sidPtr);
        }

        Marshal.ThrowExceptionForHR(hr);
        try
        {
            if (!ConvertSidToStringSid(sidPtr, out var strPtr))
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            }

            string sid;
            try
            {
                sid = Marshal.PtrToStringUni(strPtr)!;
            }
            finally
            {
                LocalFree(strPtr);
            }

            Marshal.ThrowExceptionForHR(GetAppContainerFolderPath(sid, out var folderPtr));
            string folder;
            try
            {
                folder = Marshal.PtrToStringUni(folderPtr)!;
            }
            finally
            {
                Marshal.FreeCoTaskMem(folderPtr);
            }

            return new AppContainerProfile(name, sid, folder);
        }
        finally
        {
            FreeSid(sidPtr);
        }
    }

    /// <summary>
    /// Lets this container read and execute <paramref name="directory"/> (the worker's own install
    /// folder) and everything below it. Only our own folder is ever opened up, never user data.
    /// Idempotent.
    /// </summary>
    public void GrantReadExecute(string directory)
    {
        var dir = new DirectoryInfo(directory);
        var acl = dir.GetAccessControl(AccessControlSections.Access);
        var sid = new SecurityIdentifier(Sid);
        var existing = acl.GetAccessRules(true, true, typeof(SecurityIdentifier))
            .OfType<FileSystemAccessRule>()
            .Any(r => r.IdentityReference == sid
                && r.AccessControlType == AccessControlType.Allow
                && r.FileSystemRights.HasFlag(FileSystemRights.ReadAndExecute)
                && r.InheritanceFlags.HasFlag(InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit));
        if (existing)
        {
            return;
        }

        acl.AddAccessRule(new FileSystemAccessRule(
            sid,
            FileSystemRights.ReadAndExecute,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None,
            AccessControlType.Allow));
        dir.SetAccessControl(acl);
    }
}
