[CmdletBinding()]
param(
    [string]$ExePath = 'C:\Program Files (x86)\by Decepticon\Euro Truck Simulator 2\bin\win_x64\eurotrucks2.exe',
    [string]$OutputPath = (Join-Path ([Environment]::GetFolderPath('Desktop')) 'CurPlay_ETS2_143_diagnostic.txt')
)

$ErrorActionPreference = 'Stop'

if (-not (Test-Path -LiteralPath $ExePath -PathType Leaf)) {
    throw "Executable not found: $ExePath"
}

$bytes = [System.IO.File]::ReadAllBytes($ExePath)
$stream = [System.IO.MemoryStream]::new($bytes, $false)
$reader = [System.IO.BinaryReader]::new($stream)

function Read-UInt16At([long]$Offset) {
    $stream.Position = $Offset
    return $reader.ReadUInt16()
}
function Read-UInt32At([long]$Offset) {
    $stream.Position = $Offset
    return $reader.ReadUInt32()
}
function Read-Int64At([long]$Offset) {
    $stream.Position = $Offset
    return $reader.ReadInt64()
}
function Read-AsciiZ([long]$Offset) {
    $stream.Position = $Offset
    $list = [System.Collections.Generic.List[byte]]::new()
    while ($stream.Position -lt $stream.Length) {
        $b = $reader.ReadByte()
        if ($b -eq 0) { break }
        $list.Add($b)
        if ($list.Count -ge 512) { break }
    }
    return [System.Text.Encoding]::ASCII.GetString($list.ToArray())
}

try {
    if ((Read-UInt16At 0) -ne 0x5A4D) { throw 'Invalid MZ signature.' }
    $pe = [long](Read-UInt32At 0x3C)
    if ((Read-UInt32At $pe) -ne 0x00004550) { throw 'PE signature not found.' }

    $machine = Read-UInt16At ($pe + 4)
    $sectionCount = Read-UInt16At ($pe + 6)
    $optionalSize = Read-UInt16At ($pe + 20)
    $optional = $pe + 24
    $magic = Read-UInt16At $optional
    if ($magic -eq 0x20B) {
        $kind = 'PE32+ (64-bit)'
        $directoryBase = $optional + 112
        $thunkSize = 8
    } elseif ($magic -eq 0x10B) {
        $kind = 'PE32 (32-bit)'
        $directoryBase = $optional + 96
        $thunkSize = 4
    } else {
        throw ('Unknown Optional Header format: 0x{0:X}' -f $magic)
    }

    $sectionTable = $optional + $optionalSize
    $sections = @()
    for ($i = 0; $i -lt $sectionCount; $i++) {
        $o = $sectionTable + ($i * 40)
        $nameBytes = $bytes[$o..($o + 7)]
        $name = [System.Text.Encoding]::ASCII.GetString($nameBytes).Trim([char]0)
        $virtualSize = Read-UInt32At ($o + 8)
        $virtualAddress = Read-UInt32At ($o + 12)
        $rawSize = Read-UInt32At ($o + 16)
        $rawPointer = Read-UInt32At ($o + 20)
        $characteristics = Read-UInt32At ($o + 36)
        $sections += [pscustomobject]@{
            Name=$name; RVA=('0x{0:X8}' -f $virtualAddress)
            VirtualSize=$virtualSize; RawSize=$rawSize
            RawOffset=('0x{0:X8}' -f $rawPointer)
            Characteristics=('0x{0:X8}' -f $characteristics)
            RawPointer=[long]$rawPointer; RawLength=[long]$rawSize
            VirtualAddress=[long]$virtualAddress; VirtualLength=[long]$virtualSize
        }
    }

    function Convert-RvaToOffset([long]$Rva) {
        foreach ($s in $sections) {
            $span = [Math]::Max($s.RawLength, $s.VirtualLength)
            if ($Rva -ge $s.VirtualAddress -and $Rva -lt ($s.VirtualAddress + $span)) {
                $delta = $Rva - $s.VirtualAddress
                if ($delta -ge $s.RawLength) { return [long]-1 }
                return [long]($s.RawPointer + $delta)
            }
        }
        if ($Rva -lt $sectionTable) { return $Rva }
        return [long]-1
    }

    $imports = [System.Collections.Generic.List[string]]::new()
    $importRva = Read-UInt32At ($directoryBase + 8)
    if ($importRva -ne 0) {
        $desc = Convert-RvaToOffset $importRva
        if ($desc -ge 0) {
            for ($d = 0; $d -lt 4096; $d++) {
                $p = $desc + ($d * 20)
                if (($p + 20) -gt $bytes.Length) { break }
                $oft = Read-UInt32At $p
                $nameRva = Read-UInt32At ($p + 12)
                $firstThunk = Read-UInt32At ($p + 16)
                if (($oft -bor $nameRva -bor $firstThunk) -eq 0) { break }
                $nameOffset = Convert-RvaToOffset $nameRva
                if ($nameOffset -lt 0) { continue }
                $dll = Read-AsciiZ $nameOffset
                $imports.Add("[$dll]")
                $thunkRva = if ($oft -ne 0) { $oft } else { $firstThunk }
                $thunkOffset = Convert-RvaToOffset $thunkRva
                if ($thunkOffset -lt 0) { continue }
                for ($t = 0; $t -lt 20000; $t++) {
                    $to = $thunkOffset + ($t * $thunkSize)
                    if (($to + $thunkSize) -gt $bytes.Length) { break }
                    if ($thunkSize -eq 8) {
                        $value = Read-Int64At $to
                        if ($value -eq 0) { break }
                        if ($value -lt 0) {
                            $imports.Add(('  ordinal #{0}' -f ($value -band 0xFFFF)))
                            continue
                        }
                    } else {
                        $value = [long](Read-UInt32At $to)
                        if ($value -eq 0) { break }
                        if (($value -band 0x80000000L) -ne 0) {
                            $imports.Add(('  ordinal #{0}' -f ($value -band 0xFFFF)))
                            continue
                        }
                    }
                    $hintNameOffset = Convert-RvaToOffset ([long]$value)
                    if ($hintNameOffset -ge 0) {
                        $func = Read-AsciiZ ($hintNameOffset + 2)
                        if ($func) { $imports.Add("  $func") }
                    }
                }
            }
        }
    }

    # Version marker and a bounded string scan help identify the renderer and screen path.
    $stringHits = [System.Collections.Generic.List[string]]::new()
    $asciiText = [System.Text.Encoding]::ASCII.GetString($bytes)
    $unicodeText = [System.Text.Encoding]::Unicode.GetString($bytes)
    $stringPattern = '(?i)(d3d11\\.dll|dxgi\\.dll|opengl32\\.dll|D3D11CreateDevice|CreateDXGIFactory[A-Za-z0-9]*|IDXGISwapChain|ID3D11[A-Za-z0-9_]*|Direct3D|OpenGL|memserver_texture_queue_processor|memserver|texture_queue|gps_screen|dashboard_screen|screen_[a-z0-9_]+|render_[a-z0-9_]+)'
    foreach ($match in [regex]::Matches($asciiText, $stringPattern)) {
        $offset = [long]$match.Index
        $sectionName = 'header'
        $rvaText = 'n/a'
        foreach ($s in $sections) {
            if ($offset -ge $s.RawPointer -and $offset -lt ($s.RawPointer + $s.RawLength)) {
                $sectionName = $s.Name
                $rvaText = ('0x{0:X8}' -f ($s.VirtualAddress + ($offset - $s.RawPointer)))
                break
            }
        }
        $stringHits.Add(('[ASCII] file=0x{0:X8} section={1} RVA={2} text={3}' -f $offset,$sectionName,$rvaText,$match.Value))
    }
    foreach ($match in [regex]::Matches($unicodeText, $stringPattern)) {
        $offset = [long]($match.Index * 2)
        $sectionName = 'header'
        $rvaText = 'n/a'
        foreach ($s in $sections) {
            if ($offset -ge $s.RawPointer -and $offset -lt ($s.RawPointer + $s.RawLength)) {
                $sectionName = $s.Name
                $rvaText = ('0x{0:X8}' -f ($s.VirtualAddress + ($offset - $s.RawPointer)))
                break
            }
        }
        $stringHits.Add(('[UTF16] file=0x{0:X8} section={1} RVA={2} text={3}' -f $offset,$sectionName,$rvaText,$match.Value))
    }

    $fi = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($ExePath)
    $fileHash = (Get-FileHash -LiteralPath $ExePath -Algorithm SHA256).Hash
    $selected = $imports | Where-Object {
        $_ -match '^\[(d3d11|dxgi|user32|gdi32|kernel32|d3dcompiler|winmm)\.dll\]$' -or
        $_ -match 'Present|ResizeBuffers|CreateTexture2D|Map$|Unmap$|PrintWindow|GetDIBits|FindWindow|GetWindowThreadProcessId|CreateWindowEx|GetProcAddress|LoadLibrary'
    }

    $lines = [System.Collections.Generic.List[string]]::new()
    $lines.Add('CurPlay / ETS2 1.43 executable diagnostic v2')
    $lines.Add(('Generated: {0:yyyy-MM-dd HH:mm:ss zzz}' -f (Get-Date)))
    $lines.Add("File: $ExePath")
    $lines.Add("FileVersion: $($fi.FileVersion)")
    $lines.Add("ProductVersion: $($fi.ProductVersion)")
    $lines.Add("Format: $kind")
    $lines.Add(('Machine: 0x{0:X4}' -f $machine))
    $lines.Add("FileSize: $($bytes.Length)")
    $lines.Add("SHA256: $fileHash")
    $lines.Add('')
    $lines.Add('SECTIONS:')
    foreach ($s in $sections) {
        $lines.Add(('{0} RVA={1} VirtualSize={2} RawSize={3} RawOffset={4} Flags={5}' -f $s.Name,$s.RVA,$s.VirtualSize,$s.RawSize,$s.RawOffset,$s.Characteristics))
        if ($s.Name -eq '.text' -and $s.RawLength -gt 0 -and ($s.RawPointer + $s.RawLength) -le $bytes.Length) {
            $segment = [byte[]]::new([int]$s.RawLength)
            [Array]::Copy($bytes, [int]$s.RawPointer, $segment, 0, [int]$s.RawLength)
            $hasher = [System.Security.Cryptography.SHA256]::Create()
            try {
                $sha = ([BitConverter]::ToString($hasher.ComputeHash($segment))).Replace('-', '')
            } finally {
                $hasher.Dispose()
            }
            $lines.Add("TEXT_SHA256: $sha")
        }
    }
    $lines.Add('')
    $lines.Add('GRAPHICS-RELATED IMPORTS:')
    foreach ($item in $selected) { $lines.Add($item) }
    $lines.Add('')
    $lines.Add('')
    $lines.Add('RENDERER / SCREEN STRING SCAN:')
    if ($stringHits.Count -eq 0) {
        $lines.Add('No matching ASCII/UTF-16 strings found.')
    } else {
        foreach ($hit in ($stringHits | Select-Object -Unique | Select-Object -First 250)) { $lines.Add($hit) }
    }
    $lines.Add('')
    $lines.Add('END OF REPORT')

    $lines | Set-Content -LiteralPath $OutputPath -Encoding UTF8
    Write-Host "Done. Report saved: $OutputPath" -ForegroundColor Green
    Write-Host 'Open the report file and send its contents.'
}
finally {
    $reader.Dispose()
    $stream.Dispose()
}
