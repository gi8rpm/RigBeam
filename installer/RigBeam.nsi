; RigBeam installer. Build with: makensis /DVERSION=1.2.0 installer/RigBeam.nsi  (after building build/RigBeam.exe)
; Installs for the current user only, so updates need no administrator prompt.
; RigBeam runs it with /S /UPDATE to update itself.
Unicode true
!include MUI2.nsh
!include x64.nsh
!include LogicLib.nsh
!include FileFunc.nsh

!ifndef VERSION
  !define VERSION "1.2.0"
!endif
!define UNKEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\RigBeam"
!define RUNKEY "Software\Microsoft\Windows\CurrentVersion\Run"

Name "RigBeam"
BrandingText "RigBeam ${VERSION} - Made by GI8RPM"
OutFile "..\build\RigBeam-Setup.exe"
InstallDir "$LOCALAPPDATA\Programs\RigBeam"
RequestExecutionLevel user
SetCompressor /SOLID lzma
VIProductVersion "${VERSION}.0"
VIAddVersionKey ProductName "RigBeam"
VIAddVersionKey FileDescription "RigBeam installer"
VIAddVersionKey FileVersion "${VERSION}"
VIAddVersionKey ProductVersion "${VERSION}"
VIAddVersionKey CompanyName "GI8RPM"
VIAddVersionKey LegalCopyright "Made by GI8RPM"

Var Update
Var Autostart

!define MUI_ICON "..\assets\RigBeam.ico"
!define MUI_UNICON "..\assets\RigBeam.ico"
!define MUI_ABORTWARNING
!define MUI_COMPONENTSPAGE_NODESC
!define MUI_FINISHPAGE_RUN "$INSTDIR\RigBeam.exe"
!define MUI_FINISHPAGE_RUN_TEXT "Start RigBeam"
!define MUI_FINISHPAGE_SHOWREADME "$INSTDIR\Guide.txt"
!define MUI_FINISHPAGE_SHOWREADME_TEXT "Read the setup guide"
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_COMPONENTS
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "English"

; Leaves $0 = 0 if RigBeam is not running.
!macro IsRunning
  System::Call 'kernel32::OpenMutexW(i 0x100000, i 0, w "RigBeam.SingleInstance") p .r0'
  ${If} $0 <> 0
    System::Call 'kernel32::CloseHandle(p r0)'
    StrCpy $0 1
  ${EndIf}
!macroend

!macro CloseApp un
Function ${un}CloseApp
  retry:
  !insertmacro IsRunning
  ${If} $0 <> 0
    MessageBox MB_RETRYCANCEL|MB_ICONEXCLAMATION "RigBeam is running. Close it, then choose Retry." /SD IDCANCEL IDRETRY retry
    SetErrorLevel 2
    Quit
  ${EndIf}
FunctionEnd
!macroend
!insertmacro CloseApp ""
!insertmacro CloseApp "un."

; During an update RigBeam is just closing. Give it up to 30 seconds.
Function WaitForApp
  StrCpy $1 0
  ${Do}
    !insertmacro IsRunning
    ${If} $0 = 0
      ${ExitDo}
    ${EndIf}
    IntOp $1 $1 + 1
    ${If} $1 > 120
      SetErrorLevel 2
      Quit
    ${EndIf}
    Sleep 250
  ${Loop}
  ; The .exe can stay locked for a moment after the program has ended.
  StrCpy $1 0
  ${DoWhile} $1 < 40
    ${IfNot} ${FileExists} "$INSTDIR\RigBeam.exe"
      ${ExitDo}
    ${EndIf}
    ClearErrors
    FileOpen $0 "$INSTDIR\RigBeam.exe" a
    ${IfNot} ${Errors}
      FileClose $0
      ${ExitDo}
    ${EndIf}
    IntOp $1 $1 + 1
    Sleep 250
  ${Loop}
  ClearErrors
FunctionEnd

; Version 1.0.0 was installed for all users in Program Files. Remove it, which needs one administrator prompt.
Function RemoveOldVersion
  SetRegView 64
  ReadRegStr $1 HKLM "${UNKEY}" "InstallLocation"
  ${If} $1 != ""
  ${AndIf} ${FileExists} "$1\Uninstall.exe"
    MessageBox MB_OKCANCEL|MB_ICONINFORMATION "RigBeam 1.0.0 is installed for all users. It will be removed first, and Windows will ask for permission. Your radios and settings are kept." /SD IDOK IDOK remove
    Quit
    remove:
    ExecShell "runas" "$1\Uninstall.exe" "/S"
    StrCpy $2 0
    ${Do}
      Sleep 500
      ReadRegStr $3 HKLM "${UNKEY}" "InstallLocation"
      IntOp $2 $2 + 1
    ${LoopUntil} $3 == ""
    ${OrIf} $2 > 120
    ${If} $3 != ""
      MessageBox MB_ICONSTOP "The old version was not removed. Uninstall RigBeam in Windows Settings, then run this setup again." /SD IDOK
      Quit
    ${EndIf}
  ${EndIf}
FunctionEnd

Function .onInit
  ${IfNot} ${RunningX64}
    MessageBox MB_ICONSTOP "RigBeam needs 64-bit Windows." /SD IDOK
    Quit
  ${EndIf}
  SetRegView 64
  ReadRegDWORD $0 HKLM "SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full" "Release"
  ${If} $0 < 378389
    MessageBox MB_ICONSTOP "RigBeam needs Microsoft .NET Framework 4.5 or later. Windows 10 and 11 include it. On older versions, install it from Microsoft and run this setup again." /SD IDOK
    Quit
  ${EndIf}
  ReadRegStr $1 HKCU "${UNKEY}" "InstallLocation"
  ${If} $1 != ""
    StrCpy $INSTDIR $1
  ${EndIf}
  StrCpy $Update 0
  ${GetParameters} $2
  ClearErrors
  ${GetOptions} $2 "/UPDATE" $3
  ${IfNot} ${Errors}
    StrCpy $Update 1
  ${EndIf}
  ClearErrors
  ${If} $Update = 1
    Call WaitForApp
  ${Else}
    Call CloseApp
  ${EndIf}
FunctionEnd

Function .onInstSuccess
  ${If} $Update = 1
    Exec '"$INSTDIR\RigBeam.exe"'
  ${EndIf}
FunctionEnd

; Even if an update fails, do not leave the user without the program.
Function .onInstFailed
  ${If} $Update = 1
    Exec '"$INSTDIR\RigBeam.exe"'
  ${EndIf}
FunctionEnd

Section "RigBeam" Main
  SectionIn RO
  ReadRegStr $Autostart HKCU "${RUNKEY}" "RigBeam"
  Call RemoveOldVersion
  SetOutPath "$INSTDIR\hamlib"
  File "..\third-party\hamlib\*.*"
  SetOutPath "$INSTDIR"
  File "..\build\RigBeam.exe"
  File "..\src\RigBeam.exe.config"
  File "Guide.txt"
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  CreateShortcut "$SMPROGRAMS\RigBeam.lnk" "$INSTDIR\RigBeam.exe"
  ${If} $Autostart != ""
    WriteRegStr HKCU "${RUNKEY}" "RigBeam" '"$INSTDIR\RigBeam.exe"'
  ${EndIf}
  WriteRegStr HKCU "${UNKEY}" "DisplayName" "RigBeam"
  WriteRegStr HKCU "${UNKEY}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "${UNKEY}" "Publisher" "GI8RPM"
  WriteRegStr HKCU "${UNKEY}" "DisplayIcon" "$INSTDIR\RigBeam.exe"
  WriteRegStr HKCU "${UNKEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${UNKEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegStr HKCU "${UNKEY}" "QuietUninstallString" '"$INSTDIR\Uninstall.exe" /S'
  WriteRegDWORD HKCU "${UNKEY}" "NoModify" 1
  WriteRegDWORD HKCU "${UNKEY}" "NoRepair" 1
  SectionGetSize ${Main} $0
  WriteRegDWORD HKCU "${UNKEY}" "EstimatedSize" $0
SectionEnd

Section "Desktop shortcut"
  ${If} $Update = 0
    CreateShortcut "$DESKTOP\RigBeam.lnk" "$INSTDIR\RigBeam.exe"
  ${EndIf}
SectionEnd

Function un.onInit
  SetRegView 64
  Call un.CloseApp
FunctionEnd

Section "Uninstall"
  Delete "$SMPROGRAMS\RigBeam.lnk"
  Delete "$DESKTOP\RigBeam.lnk"
  Delete "$INSTDIR\hamlib\rigctld.exe"
  Delete "$INSTDIR\hamlib\*.dll"
  Delete "$INSTDIR\hamlib\*.txt"
  RMDir "$INSTDIR\hamlib"
  Delete "$INSTDIR\RigBeam.exe"
  Delete "$INSTDIR\RigBeam.exe.config"
  Delete "$INSTDIR\Guide.txt"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"
  Delete "$LOCALAPPDATA\RigBeam\updates\*.*"
  RMDir "$LOCALAPPDATA\RigBeam\updates"
  RMDir "$LOCALAPPDATA\RigBeam"
  DeleteRegKey HKCU "${UNKEY}"
  DeleteRegValue HKCU "${RUNKEY}" "RigBeam"
SectionEnd
