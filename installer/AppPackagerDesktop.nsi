; App Packager Desktop per-user installer.
;
; Compiled by tools\build-installer.ps1, which supplies every define below and
; generates the uninstaller's file list from the published stage. Installs
; without elevation under the user's local programs folder so the Definitions
; folder stays writable for definitions the user saves from the application.

Unicode true
!include "MUI2.nsh"
!include "FileFunc.nsh"
!include "LogicLib.nsh"
!include "WordFunc.nsh"
!insertmacro VersionCompare

!ifndef VERSION
  !error "VERSION is required, e.g. /DVERSION=2.2.0"
!endif
!ifndef VERSION4
  !error "VERSION4 is required, e.g. /DVERSION4=2.2.0.0"
!endif
!ifndef STAGE_DIR
  !error "STAGE_DIR is required: the published folder to package"
!endif
!ifndef OUT_FILE
  !error "OUT_FILE is required: the installer path to write"
!endif
!ifndef GENERATED_DIR
  !error "GENERATED_DIR is required: the folder holding shipped-files.nsh"
!endif
!ifndef ICON_FILE
  !error "ICON_FILE is required: the application icon"
!endif
!ifndef RUNTIME_MIN
  !error "RUNTIME_MIN is required: the lowest .NET Windows Desktop Runtime version, e.g. /DRUNTIME_MIN=10.0.14"
!endif
!ifndef RUNTIME_SCRIPT
  !error "RUNTIME_SCRIPT is required: installer\Install-DesktopRuntime.ps1"
!endif

!define PRODUCT_NAME "App Packager Desktop"
!define PRODUCT_PUBLISHER "Jason Ulbright"
!define PRODUCT_EXE "ApplicationPackagerUI.exe"
!define BUILD_EXE "AppPackagerBuild.exe"
!define ARP_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\AppPackagerDesktop"
!define INSTALL_KEY "Software\AppPackagerDesktop"

Name "${PRODUCT_NAME}"
OutFile "${OUT_FILE}"
RequestExecutionLevel user
InstallDir "$LOCALAPPDATA\Programs\${PRODUCT_NAME}"
InstallDirRegKey HKCU "${INSTALL_KEY}" "InstallDir"
SetCompressor /SOLID lzma
ManifestDPIAware true
BrandingText " "

VIProductVersion "${VERSION4}"
VIAddVersionKey "ProductName" "${PRODUCT_NAME}"
VIAddVersionKey "ProductVersion" "${VERSION}"
VIAddVersionKey "FileVersion" "${VERSION4}"
VIAddVersionKey "FileDescription" "${PRODUCT_NAME} Setup"
VIAddVersionKey "CompanyName" "${PRODUCT_PUBLISHER}"
VIAddVersionKey "LegalCopyright" "MIT License"

!define MUI_ICON "${ICON_FILE}"
!define MUI_UNICON "${ICON_FILE}"
!define MUI_ABORTWARNING
!define MUI_FINISHPAGE_RUN "$INSTDIR\${PRODUCT_EXE}"
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "English"

!define RUNTIME_URL "https://dotnet.microsoft.com/download/dotnet/10.0"

; The uninstaller is built before the installer so that it can be signed. Windows Defender removes an unsigned
; Uninstall.exe that the installer writes (a cloud heuristic, seen as Trojan:Win32/Bearfoos.A!ml) together with the
; uninstall registry entry. tools\build-installer.ps1 builds in two passes:
;   1. BUILD_UNINSTALLER: this script compiles to a small generator that writes the uninstaller to UNINSTALLER_FILE
;      and ends. The release signs that file.
;   2. SIGNED_UNINSTALLER: this script compiles to the installer, which carries the signed file as Uninstall.exe.
; Without SIGNED_UNINSTALLER (a local build) the installer writes its own, unsigned uninstaller as before.
!ifdef SIGNED_UNINSTALLER
  !pragma warning disable 6020
!endif

!ifdef BUILD_UNINSTALLER
!ifndef UNINSTALLER_FILE
  !error "UNINSTALLER_FILE is required with BUILD_UNINSTALLER: the path of the uninstaller to write"
!endif
Function .onInit
  WriteUninstaller "${UNINSTALLER_FILE}"
  SetErrorLevel 0
  Quit
FunctionEnd

Section "Install"
  ; Pass 1 installs nothing: .onInit ends the run.
SectionEnd
!else
; Sets $R0 to 1 when a Microsoft.WindowsDesktop.App (x64) release at RUNTIME_MIN or newer is installed, else to 0. It reads
; the 64-bit registry list and the runtime folders, the two sources of Install-DesktopRuntime.ps1, and starts no PowerShell:
; PowerShell in Constrained Language Mode cannot run that script, and the installer must not then conclude that the runtime
; is missing. A pre-release (a name with a hyphen) does not count.
Function CheckDesktopRuntimeVersion
  ; $R2 is the name that the caller found. A runtime name has exactly three numeric parts, such as 10.0.15, the way the
  ; application host reads it. A pre-release (10.0.15-rc.1), a name of four parts and any other text do not count.
  Push $R5
  Push $R6
  Push $R7
  Push $R8
  StrCpy $R5 0
  StrCpy $R6 0
  StrCpy $R7 ""
  StrCpy $R8 1
  ${Do}
    StrCpy $R3 $R2 1 $R5
    ${If} $R3 == ""
      ${Break}
    ${EndIf}
    ${If} $R3 == "."
      ${If} $R7 == ""
      ${OrIf} $R7 == "."
        StrCpy $R8 0
      ${EndIf}
      IntOp $R6 $R6 + 1
    ${ElseIf} $R3 S< "0"
    ${OrIf} $R3 S> "9"
      StrCpy $R8 0
    ${EndIf}
    StrCpy $R7 $R3
    IntOp $R5 $R5 + 1
  ${Loop}
  ${If} $R7 == "."
  ${OrIf} $R6 != 2
    StrCpy $R8 0
  ${EndIf}
  ${If} $R8 == 1
    ${VersionCompare} "$R2" "${RUNTIME_MIN}" $R3
    ${If} $R3 != 2
      StrCpy $R0 1
    ${EndIf}
  ${EndIf}
  Pop $R8
  Pop $R7
  Pop $R6
  Pop $R5
FunctionEnd

; The folder names under <root>\shared\Microsoft.WindowsDesktop.App. The root is on the stack.
Function CheckDesktopRuntimeFolder
  Exch $R4
  Push $R5
  ${If} $R4 != ""
    FindFirst $R5 $R2 "$R4\shared\Microsoft.WindowsDesktop.App\*"
    ${DoWhile} $R2 != ""
      ${If} $R2 != "."
      ${AndIf} $R2 != ".."
        ; A runtime is a folder: a file with a version as its name does not count.
        ${If} ${FileExists} "$R4\shared\Microsoft.WindowsDesktop.App\$R2\*.*"
          Call CheckDesktopRuntimeVersion
        ${EndIf}
      ${EndIf}
      FindNext $R5 $R2
    ${Loop}
    FindClose $R5
  ${EndIf}
  Pop $R5
  Pop $R4
FunctionEnd

Function CheckDesktopRuntime
  Push $R1
  Push $R2
  Push $R3
  StrCpy $R0 0
  SetRegView 64
  StrCpy $R1 0
  ${Do}
    EnumRegValue $R2 HKLM "SOFTWARE\dotnet\Setup\InstalledVersions\x64\sharedfx\Microsoft.WindowsDesktop.App" $R1
    ${If} $R2 == ""
      ${Break}
    ${EndIf}
    Call CheckDesktopRuntimeVersion
    IntOp $R1 $R1 + 1
  ${Loop}
  ReadRegStr $R1 HKLM "SOFTWARE\dotnet\Setup\InstalledVersions\x64" "InstallLocation"
  Push $R1
  Call CheckDesktopRuntimeFolder
  ReadEnvStr $R1 "DOTNET_ROOT"
  Push $R1
  Call CheckDesktopRuntimeFolder
  Push "$PROGRAMFILES64\dotnet"
  Call CheckDesktopRuntimeFolder
  SetRegView 32
  Pop $R3
  Pop $R2
  Pop $R1
FunctionEnd

Section "Install"
  ; The application is not self-contained: it needs the .NET Windows Desktop Runtime (x64) at the minimum
  ; version, and the runtime is not shipped. The script checks for it before any file is copied. When it is
  ; missing or older, the script downloads the latest 10.x runtime installer from Microsoft over https, checks
  ; the Microsoft signature and the version, and runs it (Windows asks for consent). A failure stops here.
  InitPluginsDir
  File "/oname=$PLUGINSDIR\Install-DesktopRuntime.ps1" "${RUNTIME_SCRIPT}"
  DetailPrint "Checking for the .NET Windows Desktop Runtime ${RUNTIME_MIN} or newer (x64)..."
  ${If} ${Silent}
    StrCpy $2 " -Quiet"
  ${Else}
    StrCpy $2 ""
  ${EndIf}
  ; The installer finds an installed runtime itself, so a computer that restricts PowerShell (Constrained Language Mode)
  ; still installs. The script runs only when no runtime is found: it downloads and installs one.
  Call CheckDesktopRuntime
  ${If} $R0 == 1
    DetailPrint "Found the .NET Windows Desktop Runtime ${RUNTIME_MIN} or newer (x64)."
    StrCpy $0 0
  ${Else}
    nsExec::ExecToLog 'powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "$PLUGINSDIR\Install-DesktopRuntime.ps1" -MinimumVersion ${RUNTIME_MIN}$2'
    Pop $0
  ${EndIf}
  ${If} $0 == 10
    DetailPrint "The runtime is installed. Windows asks for a restart; the application can start now."
  ${ElseIf} $0 != 0
    ${If} $0 == 2
      StrCpy $1 "The .NET Windows Desktop Runtime ${RUNTIME_MIN} or newer is required and could not be downloaded. Check the internet connection, or install the runtime from ${RUNTIME_URL}, then run this installer again."
    ${ElseIf} $0 == 3
      StrCpy $1 "The .NET Windows Desktop Runtime download failed a safety check (https address, Microsoft signature or version). It was not installed. Install the runtime from ${RUNTIME_URL}, then run this installer again."
    ${ElseIf} $0 == 4
      StrCpy $1 "The .NET Windows Desktop Runtime ${RUNTIME_MIN} or newer was not installed. The installation was declined or failed. Install the runtime from ${RUNTIME_URL}, then run this installer again."
    ${ElseIf} $0 == 5
      StrCpy $1 "The .NET Windows Desktop Runtime installer ended, but the runtime ${RUNTIME_MIN} or newer is still missing. Install the runtime from ${RUNTIME_URL}, then run this installer again."
    ${Else}
      StrCpy $1 "The check for the .NET Windows Desktop Runtime ${RUNTIME_MIN} or newer failed (code $0). Install the runtime from ${RUNTIME_URL}, then run this installer again."
    ${EndIf}
    ${IfNot} ${Silent}
      MessageBox MB_ICONSTOP "$1"
    ${EndIf}
    DetailPrint "$1"
    SetErrorLevel 2
    Abort "$1"
  ${EndIf}

  SetOutPath "$INSTDIR"

  ; A running instance holds its executable open; the copy below would fail
  ; halfway, so the check runs first. Opening for append succeeds on an idle
  ; file and is refused for an executing image. A scheduled command-line build
  ; holds AppPackagerBuild.exe open the same way.
  ${If} ${FileExists} "$INSTDIR\${PRODUCT_EXE}"
    ClearErrors
    FileOpen $0 "$INSTDIR\${PRODUCT_EXE}" a
    ${If} ${Errors}
      ${IfNot} ${Silent}
        MessageBox MB_ICONSTOP "Close ${PRODUCT_NAME} and run the installer again."
      ${EndIf}
      Abort "${PRODUCT_NAME} is running."
    ${EndIf}
    FileClose $0
  ${EndIf}
  ${If} ${FileExists} "$INSTDIR\${BUILD_EXE}"
    ClearErrors
    FileOpen $0 "$INSTDIR\${BUILD_EXE}" a
    ${If} ${Errors}
      ${IfNot} ${Silent}
        MessageBox MB_ICONSTOP "A command-line build (${BUILD_EXE}) is running. Wait for it to finish and run the installer again."
      ${EndIf}
      Abort "${BUILD_EXE} is running."
    ${EndIf}
    FileClose $0
  ${EndIf}

  ; The previous version's uninstaller removes the files it shipped, so a
  ; definition dropped from the catalog does not linger. Files it did not ship,
  ; such as definitions the user saved, are not in its list and stay.
  ${If} ${FileExists} "$INSTDIR\Uninstall.exe"
    ExecWait '"$INSTDIR\Uninstall.exe" /S _?=$INSTDIR'
    Delete "$INSTDIR\Uninstall.exe"
  ${EndIf}

  File /r "${STAGE_DIR}\*.*"
!ifdef SIGNED_UNINSTALLER
  File "/oname=$INSTDIR\Uninstall.exe" "${SIGNED_UNINSTALLER}"
!else
  WriteUninstaller "$INSTDIR\Uninstall.exe"
!endif

  CreateShortcut "$SMPROGRAMS\${PRODUCT_NAME}.lnk" "$INSTDIR\${PRODUCT_EXE}"

  WriteRegStr HKCU "${INSTALL_KEY}" "InstallDir" "$INSTDIR"
  WriteRegStr HKCU "${ARP_KEY}" "DisplayName" "${PRODUCT_NAME}"
  WriteRegStr HKCU "${ARP_KEY}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "${ARP_KEY}" "Publisher" "${PRODUCT_PUBLISHER}"
  WriteRegStr HKCU "${ARP_KEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${ARP_KEY}" "DisplayIcon" "$INSTDIR\${PRODUCT_EXE}"
  WriteRegStr HKCU "${ARP_KEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegStr HKCU "${ARP_KEY}" "QuietUninstallString" '"$INSTDIR\Uninstall.exe" /S'
  WriteRegDWORD HKCU "${ARP_KEY}" "NoModify" 1
  WriteRegDWORD HKCU "${ARP_KEY}" "NoRepair" 1
  ${GetSize} "$INSTDIR" "/S=0K" $0 $1 $2
  IntFmt $0 "0x%08X" $0
  WriteRegDWORD HKCU "${ARP_KEY}" "EstimatedSize" "$0"
SectionEnd
!endif

Section "Uninstall"
  ; One Delete per shipped file and one RMDir per shipped folder, generated
  ; from the stage at build time. Folders holding user files are left in place
  ; because RMDir without /r refuses a non-empty folder.
  !include "${GENERATED_DIR}\shipped-files.nsh"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"
  Delete "$SMPROGRAMS\${PRODUCT_NAME}.lnk"
  DeleteRegKey HKCU "${ARP_KEY}"
  DeleteRegKey HKCU "${INSTALL_KEY}"
SectionEnd
