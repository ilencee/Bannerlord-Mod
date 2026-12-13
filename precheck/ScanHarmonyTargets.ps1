param(
    [string]$ModulesRoot = 'G:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord\Modules',
    [string]$CecilPath    = 'G:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord\Modules\Bannerlord.Harmony\bin\Win64_Shipping_Client\Mono.Cecil.dll'
)

# Scans every module DLL for HarmonyPatch attributes and prints:
#   module | patchClass | targetType | targetMember | kind | patchMethod
# ASCII only on purpose (PowerShell 5.1 + UTF-8 without BOM breaks on non-ASCII).

Add-Type -Path $CecilPath

$script:methodTypes = @('Normal','Getter','Setter','Constructor','StaticConstructor','Infix','Prefix','Postfix','Transpiler','Finalizer','ReversePatch','ILManipulator')

function Convert-PatchAttr($ca) {
    $typeName = ''
    $member   = ''
    $kind     = ''
    foreach ($arg in $ca.ConstructorArguments) {
        $tn = $arg.Type.FullName
        if ($tn -eq 'System.Type' -or $tn -eq 'System.RuntimeTypeHandle') {
            if ($null -ne $arg.Value -and $arg.Value -is [Mono.Cecil.TypeReference]) {
                $typeName = $arg.Value.Name
            }
        } elseif ($tn -eq 'System.String') {
            $s = [string]$arg.Value
            if ($script:methodTypes -contains $s) { $kind = $s }
            elseif ([string]::IsNullOrEmpty($member)) { $member = $s }
            else { $member = $member + '/' + $s }
        } elseif ($tn -eq 'HarmonyLib.MethodType' -or $tn -like '*MethodType') {
            $kind = [string]$arg.Value
        }
    }
    foreach ($p in $ca.Properties) {
        if ($p.Name -eq 'DeclaringType' -and $null -ne $p.Argument.Value) {
            $typeName = $p.Argument.Value.Name
        }
        if ($p.Name -eq 'MethodName') { $member = [string]$p.Argument.Value }
        if ($p.Name -eq 'MethodType') { $kind = [string]$p.Argument.Value }
    }
    return [pscustomobject]@{ Type = $typeName; Member = $member; Kind = $kind }
}

$skip = @('Native','SandBox','SandBoxCore','StoryMode','CustomBattle','Multiplayer','BirthAndDeath')
$results = @()

$moduleDirs = Get-ChildItem $ModulesRoot -Directory | Where-Object { $skip -notcontains $_.Name }

foreach ($md in $moduleDirs) {
    $binDir = Join-Path $md.FullName 'bin\Win64_Shipping_Client'
    if (-not (Test-Path $binDir)) { continue }
    $dlls = Get-ChildItem $binDir -Filter *.dll -File -ErrorAction SilentlyContinue
    foreach ($dll in $dlls) {
        if ($dll.Name -in @('0Harmony.dll','Mono.Cecil.dll','Mono.Cecil.Rocks.dll','Mono.Cecil.Mdb.dll','Mono.Cecil.Pdb.dll')) { continue }
        if ($dll.Name -like 'MonoMod*') { continue }
        $asm = $null
        try { $asm = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($dll.FullName) } catch { continue }

        $allTypes = New-Object System.Collections.ArrayList
        $stack = New-Object System.Collections.Stack
        foreach ($t in $asm.MainModule.Types) { $stack.Push($t) }
        while ($stack.Count -gt 0) {
            $t = $stack.Pop()
            [void]$allTypes.Add($t)
            foreach ($n in $t.NestedTypes) { $stack.Push($n) }
        }

        foreach ($t in $allTypes) {
            $classTargets = @()
            foreach ($ca in $t.CustomAttributes) {
                if ($ca.AttributeType.Name -like 'HarmonyPatch*') { $classTargets += (Convert-PatchAttr $ca) }
            }
            foreach ($m in $t.Methods) {
                $methTargets = @()
                foreach ($ca in $m.CustomAttributes) {
                    if ($ca.AttributeType.Name -like 'HarmonyPatch*') { $methTargets += (Convert-PatchAttr $ca) }
                }
                $use = @()
                if ($methTargets.Count -gt 0) { $use = $methTargets }
                elseif ($classTargets.Count -gt 0) { $use = $classTargets }
                foreach ($u in $use) {
                    $results += [pscustomobject]@{
                        Module     = $md.Name
                        Dll        = $dll.Name
                        PatchClass = $t.FullName
                        PatchMeth  = $m.Name
                        TargetType = $u.Type
                        TargetMem  = $u.Member
                        Kind       = $u.Kind
                    }
                }
            }
        }
        $asm.Dispose()
    }
}

$results | Sort-Object Module, TargetType, TargetMem | ForEach-Object {
    '{0}|{1}|{2}|{3}|{4}|{5}' -f $_.Module, $_.PatchClass, $_.TargetType, $_.TargetMem, $_.Kind, $_.PatchMeth
}
