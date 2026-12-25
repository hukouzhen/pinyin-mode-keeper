using System;
using System.Runtime.InteropServices;

internal static class Tsf
{
    internal static readonly Guid Pinyin = new Guid("81d4e9c9-1d3b-41bc-9e6c-4b40bf79e35e");
    internal static readonly Guid PinyinProfile = new Guid("fa550b04-5ad7-411f-a5ac-ca038ec515d7");
    internal static readonly Guid Keyboard = new Guid("34745c63-b2f0-4784-8b67-5e12c8701a31");
    internal static readonly Guid Bar = new Guid("ebb08c45-6c4a-4fdc-ae53-4eb8c4c7db8e");
    internal static readonly Guid Profiles = new Guid("33c53a50-f456-4884-b049-85fd643ecfed");

    [ComImport, Guid("87955690-e627-11d2-8ddb-00105a2799b5"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface ILanguageBar
    {
        void AdviseEventSink();
        void UnAdviseEventSink();
        void GetThreadMarshalInterface();
        void GetThreadLangBarItemMgr();
        [PreserveSig] int GetInputProcessorProfiles(uint tid, out IProfiles profiles, out uint actualTid);
    }
    [ComImport, Guid("1f02b6c5-7842-4ee6-8a0b-9a24183a95ca"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IProfiles
    {
        void Register();
        void Unregister();
        void AddLanguageProfile();
        void RemoveLanguageProfile();
        void EnumInputProcessorInfo();
        [PreserveSig] int GetDefaultLanguageProfile(ushort language, ref Guid category, out Guid clsid, out Guid profile);
        void SetDefaultLanguageProfile();
        void ActivateLanguageProfile();
        [PreserveSig] int GetActiveLanguageProfile(ref Guid clsid, out ushort language, out Guid profile);
        void GetLanguageProfileDescription();
        [PreserveSig] int GetCurrentLanguage(out ushort language);
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct Profile
    {
        internal uint type;
        internal ushort language;
        internal Guid clsid, profile, category;
        internal IntPtr substitute;
        internal uint caps;
        internal IntPtr layout;
        internal uint flags;
    }
    [ComImport, Guid("71c6e74c-0f28-11d8-a82a-00065b84435c"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IProfileManager
    {
        void ActivateProfile();
        void DeactivateProfile();
        void GetProfile();
        [PreserveSig] int EnumProfiles(ushort language, out IProfileEnum profiles);
        void ReleaseInputProcessor();
        void RegisterProfile();
        void UnregisterProfile();
        [PreserveSig] int GetActiveProfile(ref Guid category, out Profile p);
    }
    [ComImport, Guid("71c6e74d-0f28-11d8-a82a-00065b84435c"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IProfileEnum
    {
        void Clone();
        [PreserveSig] int Next(uint count, out Profile p, out uint fetched);
    }
}
