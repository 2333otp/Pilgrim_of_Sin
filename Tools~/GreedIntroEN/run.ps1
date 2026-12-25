param($cs, $src, $dst, $font)
Add-Type -Path $cs -ReferencedAssemblies System.Drawing
[GreedGen]::Run($src, $dst, $font)
