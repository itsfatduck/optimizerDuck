<#
.SYNOPSIS
    Inspects the installed WPF-UI assembly and XML docs to verify symbol names,
    control properties, and Dark/Light theme brushes.

.PARAMETER Symbol
    Regex pattern to search SymbolRegular and SymbolFilled enum names.

.PARAMETER Control
    Control name or regex pattern under Wpf.Ui.Controls.

.PARAMETER Brush
    Regex pattern to search Dark and Light theme brush and color keys.

.PARAMETER Version
    WPF-UI NuGet package version to inspect (default: 4.3.0).
#>
[CmdletBinding()]
param(
    [string]$Symbol,
    [string]$Control,
    [string]$Brush,
    [string]$Version = "4.3.0"
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

if ((-not $Symbol) -and (-not $Control) -and (-not $Brush)) {
    Write-Output "Usage: inspect_wpfui.ps1 [-Symbol <regex>] [-Control <regex>] [-Brush <regex>] [-Version 4.3.0]"
    Write-Output "Examples:"
    Write-Output "  .\inspect_wpfui.ps1 -Symbol '^App'"
    Write-Output "  .\inspect_wpfui.ps1 -Control '^Card'"
    Write-Output "  .\inspect_wpfui.ps1 -Brush 'Card|Divider|TextFill'"
    exit 0
}

$pkgRoot = Join-Path $env:USERPROFILE (".nuget\packages\wpf-ui\" + $Version)
$dllPath = Join-Path $pkgRoot "lib\net481\Wpf.Ui.dll"
$xmlPath = Join-Path $pkgRoot "lib\net481\Wpf.Ui.xml"

if (-not (Test-Path $dllPath)) {
    throw "Could not find net481 Wpf.Ui.dll at '$dllPath'."
}

Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase
$null = [System.Windows.Application]::Current
$null = [System.IO.Packaging.PackUriHelper]::UriSchemePack
$asm = [System.Reflection.Assembly]::LoadFrom($dllPath)

[xml]$xmlDoc = $null
if (Test-Path $xmlPath) {
    [xml]$xmlDoc = Get-Content -Path $xmlPath -Raw
}

if ($Symbol) {
    Write-Output "=== SymbolRegular matching '$Symbol' ==="
    $regType = $asm.GetType("Wpf.Ui.Controls.SymbolRegular")
    $regNames = @([Enum]::GetNames($regType) | Where-Object { $_ -match $Symbol } | Sort-Object)
    if ($regNames.Count -gt 0) {
        $regNames | Select-Object -First 60 | ForEach-Object { Write-Output "  $_" }
        if ($regNames.Count -gt 60) {
            $totalReg = $regNames.Count
            Write-Output "  ... ($totalReg total matches; narrow regex to see more)"
        }
    }
    else {
        Write-Output "  [!] No SymbolRegular matches."
    }

    Write-Output "=== SymbolFilled matching '$Symbol' ==="
    $fillType = $asm.GetType("Wpf.Ui.Controls.SymbolFilled")
    $fillNames = @([Enum]::GetNames($fillType) | Where-Object { $_ -match $Symbol } | Sort-Object)
    if ($fillNames.Count -gt 0) {
        $fillNames | Select-Object -First 30 | ForEach-Object { Write-Output "  $_" }
        if ($fillNames.Count -gt 30) {
            $totalFill = $fillNames.Count
            Write-Output "  ... ($totalFill total matches; narrow regex to see more)"
        }
    }
    else {
        Write-Output "  [i] No SymbolFilled matches."
    }
}

if ($Control) {
    Write-Output "=== Wpf.Ui.Controls matching '$Control' ==="
    $types = @(
        $asm.GetExportedTypes() |
            Where-Object { ($_.Namespace -eq "Wpf.Ui.Controls") -and ($_.Name -match $Control) } |
            Sort-Object Name
    )

    if ($types.Count -eq 0) {
        Write-Output "  [!] No exported Wpf.Ui.Controls type matches '$Control'."
    }
    else {
        $propFlags = [System.Reflection.BindingFlags]::Public -bor
            [System.Reflection.BindingFlags]::Instance -bor
            [System.Reflection.BindingFlags]::DeclaredOnly

        foreach ($t in ($types | Select-Object -First 12)) {
            $baseName = if ($null -ne $t.BaseType) { $t.BaseType.Name } else { "Object" }
            $typeName = $t.Name
            Write-Output ""
            Write-Output "[$typeName : $baseName]"

            if ($null -ne $xmlDoc) {
                $fullType = $t.FullName
                $memberNode = $xmlDoc.doc.members.member |
                    Where-Object { $_.name -eq ("T:" + $fullType) } |
                    Select-Object -First 1
                if (($null -ne $memberNode) -and ($null -ne $memberNode.summary)) {
                    $rawSummary = $memberNode.summary
                    $summaryValue = if ($rawSummary -is [System.Xml.XmlElement]) { $rawSummary.InnerText } else { [string]$rawSummary }
                    $summaryText = ($summaryValue -replace "\s+", " ").Trim()
                    if ($summaryText) {
                        Write-Output "  Summary: $summaryText"
                    }
                }
            }

            if ($t.IsEnum) {
                $joinedValues = ([Enum]::GetNames($t) | Sort-Object) -join ", "
                Write-Output "  Values: $joinedValues"
            }
            else {
                $declaredProps = @(
                    $t.GetProperties($propFlags) |
                        Select-Object -ExpandProperty Name |
                        Sort-Object -Unique
                )
                if ($declaredProps.Count -gt 0) {
                    $joinedProps = $declaredProps -join ", "
                    Write-Output "  Declared properties: $joinedProps"
                }
                else {
                    Write-Output "  Declared properties: (inherits base properties)"
                }
            }
        }
    }
}

if ($Brush) {
    Write-Output "=== Theme Brushes/Colors matching '$Brush' ==="
    $darkUri = New-Object System.Uri("/Wpf.Ui;component/Resources/Theme/Dark.xaml", [System.UriKind]::Relative)
    $lightUri = New-Object System.Uri("/Wpf.Ui;component/Resources/Theme/Light.xaml", [System.UriKind]::Relative)
    $darkDict = [System.Windows.Application]::LoadComponent($darkUri)
    $lightDict = [System.Windows.Application]::LoadComponent($lightUri)

    $matchedKeys = @(
        @($darkDict.Keys) + @($lightDict.Keys) |
            Where-Object { ($_ -is [string]) -and ($_ -match $Brush) } |
            Sort-Object -Unique
    )

    if ($matchedKeys.Count -eq 0) {
        Write-Output "  [!] No theme resource key matches '$Brush'."
    }
    else {
        foreach ($k in ($matchedKeys | Select-Object -First 80)) {
            $dv = if ($darkDict.Contains($k)) { $darkDict[$k] } else { $null }
            $lv = if ($lightDict.Contains($k)) { $lightDict[$k] } else { $null }
            $ds = if ($dv -is [System.Windows.Media.SolidColorBrush]) { $dv.Color.ToString() } elseif ($null -ne $dv) { $dv.ToString() } else { "(missing)" }
            $ls = if ($lv -is [System.Windows.Media.SolidColorBrush]) { $lv.Color.ToString() } elseif ($null -ne $lv) { $lv.ToString() } else { "(missing)" }
            Write-Output "  $k | Dark=$ds | Light=$ls"
        }
        if ($matchedKeys.Count -gt 80) {
            $totalBrushes = $matchedKeys.Count
            Write-Output "  ... ($totalBrushes total matches; narrow regex to see more)"
        }
    }
}

exit 0
