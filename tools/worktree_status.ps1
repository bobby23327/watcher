<#
.SYNOPSIS
    Shows registered worktree counts and optional matches without reading their working files.
#>
[CmdletBinding()]
param(
    [string] $Base = 'main',
    [string] $Match
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Get-RegisteredWorktree {
    $lines = git -c core.quotePath=false worktree list --porcelain
    if ($LASTEXITCODE -ne 0) { throw 'git worktree list failed.' }

    $current = $null
    foreach ($line in $lines) {
        switch -Regex ($line) {
            '^worktree (.+)$' {
                $current = [pscustomobject]@{
                    Path = $Matches[1]
                    Head = ''
                    Branch = ''
                    Locked = $false
                    Prunable = $false
                }
            }
            '^HEAD (.+)$' { $current.Head = $Matches[1] }
            '^branch (.+)$' { $current.Branch = $Matches[1] }
            '^locked( |$)' { $current.Locked = $true }
            '^prunable( |$)' { $current.Prunable = $true }
            '^$' { $current; $current = $null }
        }
    }
    if ($null -ne $current) { $current }
}

function Get-WorktreeReachability($Worktree, [string[]] $MergedBranches) {
    if (-not $Worktree.Branch) { return 'detached' }
    if ($Worktree.Branch -cin $MergedBranches) { return 'reachable' }
    return 'unmerged'
}

$worktrees = @(Get-RegisteredWorktree)
$mergedBranches = @(git for-each-ref "--merged=$Base" '--format=%(refname)' refs/heads)
if ($LASTEXITCODE -ne 0) { throw "Could not resolve worktree reachability against '$Base'." }

$counts = @{ reachable = 0; unmerged = 0; detached = 0 }
$locked = 0
$prunable = 0
$details = @(foreach ($tree in $worktrees) {
    $state = Get-WorktreeReachability $tree $mergedBranches
    $counts[$state]++
    $locked += [int] $tree.Locked
    $prunable += [int] $tree.Prunable

    $branch = $tree.Branch -creplace '^refs/heads/', ''
    if ($Match -and ($branch -like $Match -or $tree.Path -like $Match)) {
        "$state | $branch | $($tree.Head) | locked=$($tree.Locked) prunable=$($tree.Prunable) | $($tree.Path)"
    }
})

"worktrees=$($worktrees.Count) | base=$Base reachable=$($counts.reachable) unmerged=$($counts.unmerged) detached=$($counts.detached) | locked=$locked prunable=$prunable"
if ($Match) {
    "matches=$($details.Count)"
    $details
}
