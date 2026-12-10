param([Parameter(Mandatory=$true)][ValidateRange(0,2147483647)][int]$TargetPid)
$ErrorActionPreference='Stop'
$paths=@('\GPU Adapter Memory(*)\Dedicated Usage','\GPU Adapter Memory(*)\Shared Usage','\GPU Process Memory(*)\Dedicated Usage','\GPU Process Memory(*)\Shared Usage')
$stats=@(Get-Counter -Counter $paths | Select-Object -ExpandProperty CounterSamples)
$ad=@($stats | Where-Object {$_.Path -like '*\gpu adapter memory(*)\*'})
$all=@($stats | Where-Object {$_.Path -like '*\gpu process memory(*)\*'})
if(!$ad.Count -or !$all.Count){ throw 'WDDM telemetry is missing' }
$mine=@($all | Where-Object {$TargetPid -gt 0 -and $_.InstanceName -like "pid_${TargetPid}_*"})
function RequireCounters($samples,$label){
 if(!$samples.Count){throw "UNMEASURED: no $label WDDM counters"}
 foreach($group in ($samples | Group-Object InstanceName)){
  if(!$group.Name){throw "UNMEASURED: missing $label instance"}
  foreach($kind in 'Dedicated Usage','Shared Usage'){
   $rows=@($group.Group | Where-Object {($_.Path -split '\\')[-1] -eq $kind})
   if($rows.Count -ne 1){throw "UNMEASURED: incomplete $label $kind counters"}
   $s=$rows[0]
   if($null -eq $s.Status -or $s.Status -notin 0,1 -or $null -eq $s.CookedValue -or [double]::IsNaN($s.CookedValue) -or [double]::IsInfinity($s.CookedValue) -or $s.CookedValue -lt 0){throw "UNMEASURED: invalid $label $kind reading"}
  }
 }
}
RequireCounters $ad 'adapter'
if($TargetPid -gt 0){RequireCounters $mine "PID $TargetPid"}
function Rows($samples){ foreach($s in $samples){ [ordered]@{instance=$s.InstanceName; kind=($s.Path -split '\\')[-1]; bytes=[int64]$s.CookedValue; status=$s.Status} } }
$nv=@(& "$env:WINDIR\System32\nvidia-smi.exe" --query-gpu=name,memory.used --format=csv,noheader,nounits)
if($LASTEXITCODE -ne 0 -or !$nv.Count -or @($nv | Where-Object {$_ -notmatch '^\s*\S.+,\s*\d+\s*$'}).Count){throw 'UNMEASURED: no valid NVIDIA VRAM reading'}
[ordered]@{time=(Get-Date).ToString('o'); adapter=@(Rows $ad); process=@(Rows $mine); observedGpuProcessRows=$all.Count; nvidia=$nv} | ConvertTo-Json -Depth 5 -Compress
