param([switch]$Test,[switch]$Stage,[switch]$Offline)
if($Offline){$Test=$true}
$ErrorActionPreference='Stop'
Set-Location -LiteralPath $PSScriptRoot
$compiler=Get-ChildItem 'C:\Program Files\Microsoft Visual Studio\2022\*\MSBuild\Current\Bin\Roslyn\csc.exe' | Select-Object -First 1 -ExpandProperty FullName
if(!$compiler){throw 'Visual Studio 2022 Roslyn compiler required.'}
$refs="${env:ProgramFiles(x86)}\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.7.1"
$argsList=@('/nologo','/noconfig','/nostdlib+','/optimize+','/utf8output','/codepage:65001','/platform:x64','/resource:src\Island.xaml,Island.xaml','/win32icon:src\Routin.ico','src\Usage.cs','src\Island.cs')
foreach($assembly in 'mscorlib','System','System.Core','System.Drawing','System.Windows.Forms','System.Xaml','WindowsBase','PresentationCore','PresentationFramework','System.Security','System.Net.Http','System.Web.Extensions','System.Xml') {
    $argsList+="/reference:$refs\$assembly.dll"
}
if($Test) {
    $argsList+=@('/define:TEST','/target:exe','/out:tests\Check.exe','/main:Check','tests\Check.cs')
} elseif($Stage) {
    $argsList+=@('/target:winexe','/out:RoutinIsland.next.exe')
} else {
    $argsList+=@('/target:winexe','/out:RoutinIsland.exe')
}
& $compiler @argsList
if($LASTEXITCODE){throw 'Compilation failed.'}
if($Test){
    if($Offline){ & .\tests\Check.exe --offline } else { & .\tests\Check.exe }
    if($LASTEXITCODE){throw 'Tests failed.'}
}
