#!/usr/bin/env pwsh
# Gera pc/alibem.ico a partir dos icones do app Android (PNG -> ICO multiparametro).
$ErrorActionPreference = "Stop"

$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$res = Join-Path (Split-Path -Parent $here) "android/app/src/main/res"

$sources = @(
    @{ Dir = "mipmap-mdpi";    Size = 48  },
    @{ Dir = "mipmap-hdpi";    Size = 72  },
    @{ Dir = "mipmap-xhdpi";   Size = 96  },
    @{ Dir = "mipmap-xxhdpi";  Size = 144 },
    @{ Dir = "mipmap-xxxhdpi"; Size = 192 }
)

$images = @()
foreach ($src in $sources) {
    $file = Join-Path $res (Join-Path $src.Dir "ic_launcher.png")
    if (-not (Test-Path $file)) { throw "Faltando: $file" }
    $images += @{ Size = $src.Size; Bytes = [System.IO.File]::ReadAllBytes($file) }
}

$out = Join-Path $here "alibem.ico"
$stream = [System.IO.File]::Create($out)
$writer = New-Object System.IO.BinaryWriter($stream)
try {
    $writer.Write([uint16]0)             # reservado
    $writer.Write([uint16]1)             # tipo: icone
    $writer.Write([uint16]$images.Count) # quantidade

    $offset = 6 + 16 * $images.Count
    foreach ($img in $images) {
        $size = $img.Size
        $writer.Write([byte]($(if ($size -ge 256) { 0 } else { $size }))) # largura
        $writer.Write([byte]($(if ($size -ge 256) { 0 } else { $size }))) # altura
        $writer.Write([byte]0)       # cores da paleta
        $writer.Write([byte]0)       # reservado
        $writer.Write([uint16]1)     # planos
        $writer.Write([uint16]32)    # bits por pixel
        $writer.Write([uint32]$img.Bytes.Length)
        $writer.Write([uint32]$offset)
        $offset += $img.Bytes.Length
    }

    foreach ($img in $images) { $writer.Write($img.Bytes) }
}
finally {
    $writer.Close()
    $stream.Close()
}

Get-Item $out | Select-Object FullName, Length
