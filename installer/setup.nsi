Unicode true
RequestExecutionLevel admin
ManifestDPIAware true
SetCompressor /SOLID lzma
SetCompressorDictSize 32
CRCCheck force
!include MUI2.nsh
!include x64.nsh
!include WinVer.nsh
!include StrFunc.nsh
${StrStr}
Var UpgradeLite
!define OLDKEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\LiteMonitor"
!define OLDDIR "$PROGRAMFILES64\LiteMonitor"
!include package.nsh
!define REGKEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\SlimMonitor"
!define APPDIR "$PROGRAMFILES64\SlimMonitor"

Name "SlimMonitor"
!ifdef LIGHT
    OutFile "SlimMonitor-Setup-x64.exe"
!else
    OutFile "SlimMonitor-Setup-Offline-x64.exe"
!endif
InstallDir "${APPDIR}"
VIProductVersion "${FILE_VERSION}"
VIAddVersionKey "ProductName" "SlimMonitor"
VIAddVersionKey "ProductVersion" "${VERSION}"
VIAddVersionKey "FileVersion" "${FILE_VERSION}"
VIAddVersionKey "FileDescription" "SlimMonitor Setup (x64)"
VIAddVersionKey "LegalCopyright" "© 2026 Serlyra. Based on LiteMonitor © 2025 Diorser / LiteMonitor Project."
!define MUI_ICON "app.ico"
!define MUI_UNICON "app.ico"
!define MUI_ABORTWARNING
!define MUI_COMPONENTSPAGE_NODESC
!define MUI_WELCOMEPAGE_TEXT "$(Welcome)"
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_COMPONENTS
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_RUN "$INSTDIR\SlimMonitor.exe"
!define MUI_FINISHPAGE_RUN_NOTCHECKED
!insertmacro MUI_PAGE_FINISH
!define MUI_UNCONFIRMPAGE_TEXT_TOP "$(KeepData)"
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_UNPAGE_FINISH
!insertmacro MUI_LANGUAGE "SimpChinese"
!insertmacro MUI_LANGUAGE "English"

!ifdef LIGHT
LangString Welcome ${LANG_SIMPCHINESE} "SlimMonitor 轻量版将安装到 ${APPDIR}。$\r$\n$\r$\n使用系统的 .NET 8 桌面运行时 (x64)。PawnIO 驱动可在程序的“硬件与系统”中单独安装。$\r$\n$\r$\n覆盖升级前请退出旧版。检测到兼容的 LiteMonitor 安装版时将替换其程序并保留个人数据。"
LangString Welcome ${LANG_ENGLISH} "SlimMonitor will be installed in ${APPDIR} using the system .NET 8 Desktop Runtime (x64).$\r$\n$\r$\nThe optional PawnIO driver is available in Settings. Exit the old version first. Compatible LiteMonitor installations will be replaced. Personal data is preserved."
LangString NeedRuntime ${LANG_SIMPCHINESE} "未检测到 .NET 8 桌面运行时 (x64)。$\r$\n$\r$\n是否通过浏览器从微软官网下载运行时安装程序？安装完成后可返回这里继续。离线环境请使用 SlimMonitor 离线版。"
LangString NeedRuntime ${LANG_ENGLISH} "The .NET 8 Desktop Runtime (x64) is missing.$\r$\n$\r$\nDownload the installer from Microsoft in your browser? Return here after installing it. If you are offline, use the SlimMonitor offline installer."
LangString RetryRuntime ${LANG_SIMPCHINESE} "请运行下载的 .NET 8 桌面运行时安装程序。安装完成后点击“重试”重新检测。"
LangString RetryRuntime ${LANG_ENGLISH} "Run the downloaded .NET 8 Desktop Runtime installer, then select Retry to check again."
!else
LangString Welcome ${LANG_SIMPCHINESE} "SlimMonitor 将安装到 ${APPDIR}。$\r$\n$\r$\n安装包已包含 .NET 桌面运行时。PawnIO 驱动可在程序的“硬件与系统”中单独安装。$\r$\n$\r$\n覆盖升级前请退出旧版。检测到兼容的 LiteMonitor 安装版时将替换其程序并保留个人数据。"
LangString Welcome ${LANG_ENGLISH} "SlimMonitor will be installed in ${APPDIR}.$\r$\n$\r$\nThe .NET Desktop Runtime is included. The optional PawnIO driver is available in Settings.$\r$\n$\r$\nExit the old version first. Compatible LiteMonitor installations will be replaced. Personal data is preserved."
!endif
LangString KeepData ${LANG_SIMPCHINESE} "卸载 SlimMonitor 将保留个人设置、历史记录、自定义主题及单独安装的 PawnIO 驱动。"
LangString KeepData ${LANG_ENGLISH} "Uninstalling SlimMonitor keeps your settings, history, themes and any separately installed PawnIO driver."
LangString Shortcut ${LANG_SIMPCHINESE} "创建桌面快捷方式"
LangString Shortcut ${LANG_ENGLISH} "Create a desktop shortcut"
LangString Unsupported ${LANG_SIMPCHINESE} "需要 Windows 10 或 11 x64。"
LangString Unsupported ${LANG_ENGLISH} "Requires Windows 10 or 11 x64."
LangString Busy ${LANG_SIMPCHINESE} "程序文件正在使用或不可写。请从托盘退出 SlimMonitor 或 LiteMonitor 后重试。"
LangString Busy ${LANG_ENGLISH} "Program files are in use or not writable. Exit SlimMonitor from the tray and try again."
LangString Conflict ${LANG_SIMPCHINESE} "目标目录已包含其他版本的 SlimMonitor。请先移走原目录，保留其中的个人数据。"
LangString Conflict ${LANG_ENGLISH} "A different SlimMonitor installation already exists in the destination. Move it first to preserve its data."

!macro CheckClosed exe
    ${If} ${FileExists} "${exe}"
        System::Call 'kernel32::CreateFileW(w "${exe}", i 0x40000000, i 0, p 0, i 3, i 0, p 0) p.r0'
        ${If} $0 == -1
            MessageBox MB_OK|MB_ICONSTOP "$(Busy)" /SD IDOK
            Abort
        ${EndIf}
        System::Call 'kernel32::CloseHandle(p r0)'
    ${EndIf}
!macroend

!ifdef LIGHT
; 从 x64 安装位置查找正式版补丁。排除其他主版本、预览版和仅安装基础运行时的环境。
!macro PatchVersion framework file result
    StrCpy ${result} -1
    FindFirst $1 $2 "$0\shared\${framework}\8.0.*"
    ${DoWhile} $2 != ""
        StrCpy $3 $2 "" 4
        IntOp $4 $3 + 0
        ${If} $3 == $4
        ${AndIf} $4 > ${result}
        ${AndIf} ${FileExists} "$0\shared\${framework}\$2\${file}"
            StrCpy ${result} $4
        ${EndIf}
        FindNext $1 $2
    ${Loop}
    FindClose $1
!macroend

Function CheckDesktopRuntime
    retry:
    SetRegView 32
    ReadRegStr $0 HKLM "SOFTWARE\dotnet\Setup\InstalledVersions\x64" "InstallLocation"
    SetRegView 64
    ${If} $0 == ""
        StrCpy $0 "$PROGRAMFILES64\dotnet"
    ${EndIf}
    ${If} ${FileExists} "$0\dotnet.exe"
        !insertmacro PatchVersion "Microsoft.WindowsDesktop.App" "System.Windows.Forms.dll" $5
        !insertmacro PatchVersion "Microsoft.NETCore.App" "coreclr.dll" $6
        ${If} $5 >= 0
        ${AndIf} $6 >= $5
            Return
        ${EndIf}
    ${EndIf}
    IfSilent missing
    MessageBox MB_YESNO|MB_ICONQUESTION "$(NeedRuntime)" IDNO missing
    ExecShell "open" "https://aka.ms/dotnet/8.0/windowsdesktop-runtime-win-x64.exe"
    MessageBox MB_RETRYCANCEL|MB_ICONINFORMATION "$(RetryRuntime)" IDRETRY retry
    missing:
        SetErrorLevel 1603
        Abort
FunctionEnd
!endif

Function DetectLiteMonitor
    StrCpy $UpgradeLite 0
    ReadRegStr $0 HKLM "${OLDKEY}" "InstallLocation"
    ${If} $0 != "${OLDDIR}"
        Return
    ${EndIf}
    ${IfNot} ${FileExists} "${OLDDIR}\LiteMonitor.exe"
        Return
    ${EndIf}
    ${IfNot} ${FileExists} "${OLDDIR}\Uninstall.exe"
        Return
    ${EndIf}
    ClearErrors
    FileOpen $1 "${OLDDIR}\LiteMonitor.runtimeconfig.json" r
    IfErrors done
    read:
        FileRead $1 $2
        IfErrors close
        ${StrStr} $3 $2 '"LiteMonitor.Installed": true'
        StrCmp $3 "" read
        StrCpy $UpgradeLite 1
    close:
        FileClose $1
    done:
FunctionEnd

Function .onInit
    ${IfNot} ${RunningX64}
    ${OrIfNot} ${AtLeastWin10}
        MessageBox MB_OK|MB_ICONSTOP "$(Unsupported)" /SD IDOK
        Abort
    ${EndIf}
    !ifdef LIGHT
        Call CheckDesktopRuntime
    !endif
    SetRegView 64
    SetShellVarContext all
    StrCpy $INSTDIR "${APPDIR}"
    ${If} ${FileExists} "$INSTDIR\SlimMonitor.exe"
        ReadRegStr $0 HKLM "${REGKEY}" "InstallLocation"
        ${If} $0 != "$INSTDIR"
            MessageBox MB_OK|MB_ICONSTOP "$(Conflict)" /SD IDOK
            Abort
        ${EndIf}
    ${EndIf}
FunctionEnd

Section "SlimMonitor ${VERSION} (x64)"
    SectionIn RO
    !insertmacro CheckClosed "$INSTDIR\SlimMonitor.exe"
    Call DetectLiteMonitor
    ${If} $UpgradeLite == 1
        !insertmacro CheckClosed "${OLDDIR}\LiteMonitor.exe"
    ${EndIf}
    SetOutPath "$INSTDIR"
    File /r "app\*"
    ReadRegStr $0 HKLM "${REGKEY}" "InstallLocation"
    ${If} $0 == "$INSTDIR"
        ${If} ${FileExists} "$INSTDIR\coreclr.dll"
            !insertmacro RemoveOldLocales
            !ifdef LIGHT
                !insertmacro RemoveOfflineFiles
            !endif
        ${EndIf}
    ${EndIf}
    WriteUninstaller "$INSTDIR\Uninstall.exe"
    CreateShortCut "$SMPROGRAMS\SlimMonitor.lnk" "$INSTDIR\SlimMonitor.exe"
    WriteRegStr HKLM "${REGKEY}" "DisplayName" "SlimMonitor"
    WriteRegStr HKLM "${REGKEY}" "DisplayVersion" "${VERSION}"
    WriteRegStr HKLM "${REGKEY}" "InstallLocation" "$INSTDIR"
    WriteRegStr HKLM "${REGKEY}" "DisplayIcon" "$INSTDIR\SlimMonitor.exe,0"
    WriteRegStr HKLM "${REGKEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
    WriteRegStr HKLM "${REGKEY}" "QuietUninstallString" '"$INSTDIR\Uninstall.exe" /S'
    WriteRegDWORD HKLM "${REGKEY}" "EstimatedSize" ${SIZE_KB}
    WriteRegDWORD HKLM "${REGKEY}" "NoModify" 1
    WriteRegDWORD HKLM "${REGKEY}" "NoRepair" 1
    WriteRegStr HKLM "${REGKEY}" "Publisher" "Serlyra"
    WriteRegStr HKLM "${REGKEY}" "URLInfoAbout" "https://github.com/Serlyra520/SlimMonitor"

    ; 安装完成后才清理已验证的旧安装版，绝不递归删除安装目录或个人数据。
    ${If} $UpgradeLite == 1
        StrCpy $INSTDIR "${OLDDIR}"
        ReadRegDWORD $0 HKLM "${OLDKEY}" "DesktopShortcut"
        ${If} $0 == 1
            Delete "$DESKTOP\LiteMonitor.lnk"
        ${EndIf}
        Delete "$SMPROGRAMS\LiteMonitor.lnk"
        Delete "$INSTDIR\resources\LiteMonitorFPS.exe"
        !insertmacro RemoveLegacyFiles
        Delete "$INSTDIR\Uninstall.exe"
        RMDir "$INSTDIR"
        DeleteRegKey HKLM "${OLDKEY}"
        StrCpy $INSTDIR "${APPDIR}"
    ${EndIf}
SectionEnd

Section "$(Shortcut)"
    CreateShortCut "$DESKTOP\SlimMonitor.lnk" "$INSTDIR\SlimMonitor.exe"
    WriteRegDWORD HKLM "${REGKEY}" "DesktopShortcut" 1
SectionEnd

Function un.onInit
    SetRegView 64
    SetShellVarContext all
    StrCpy $INSTDIR "${APPDIR}"
FunctionEnd

Section "Uninstall"
    !insertmacro CheckClosed "$INSTDIR\SlimMonitor.exe"
    nsExec::ExecToStack '"$SYSDIR\schtasks.exe" /Delete /TN "SlimMonitor.Installed.AutoStart" /F'
    Pop $0
    Pop $1
    ReadRegDWORD $0 HKLM "${REGKEY}" "DesktopShortcut"
    ${If} $0 == 1
        Delete "$DESKTOP\SlimMonitor.lnk"
    ${EndIf}
    Delete "$SMPROGRAMS\SlimMonitor.lnk"
    !insertmacro RemoveFiles
    Delete "$INSTDIR\Uninstall.exe"
    RMDir "$INSTDIR"
    DeleteRegKey HKLM "${REGKEY}"
SectionEnd
