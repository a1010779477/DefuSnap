# Called only on the build machine. Always operate on a new copy of the full
# published package. Never modify an installed product's Windows Installer cache.
function New-DefuMaintenancePackage {
    param([string]$Source,[string]$Destination)
    [IO.File]::Copy($Source,$Destination,$false)
    $installer=$db=$view=$summary=$null
    try {
        $installer=New-Object -ComObject WindowsInstaller.Installer
        $db=$installer.OpenDatabase($Destination,1)
        # AppSearch needs the table, but there must not be a StartupValue row:
        # RegLocator looks up the raw Run string, not a file.
        $sql='CREATE TABLE %Signature% (%Signature% CHAR(72) NOT NULL, %FileName% CHAR(255) NOT NULL, %MinVersion% CHAR(20), %MaxVersion% CHAR(20), %MinSize% LONG, %MaxSize% LONG, %MinDate% LONG, %MaxDate% LONG, %Languages% CHAR(255) PRIMARY KEY %Signature%)'
        $condition='Installed AND NOT UPGRADINGPRODUCTCODE AND NOT REINSTALL AND NOT DEFUSNAPUPGRADE'
        $update="UPDATE %InstallExecuteSequence% SET %Condition%='$condition' WHERE %Action%='AppSearch' OR %Action%='MatchStartup'"
        foreach ($query in @($sql,$update)) {
            $view=$db.OpenView($query.Replace([char]'%',[char]96))
            [void]$view.Execute()
            [void]$view.Close()
            [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($view)
            $view=$null
        }
        $summary=$db.SummaryInformation(1)
        [void]$summary.GetType().InvokeMember('Property','SetProperty',$null,$summary,@(9,[Guid]::NewGuid().ToString('B').ToUpperInvariant()))
        [void]$summary.Persist()
        [void]$db.Commit()
    } finally {
        foreach($obj in @($summary,$view,$db,$installer)){
            if($null -ne $obj -and [Runtime.InteropServices.Marshal]::IsComObject($obj)){
                [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($obj)
            }
        }
    }
}
