# Hero Skins voice search: listens on the default microphone when asked, and answers with what it heard.
# Started hidden by the mod. Talks over standard input/output:
#   in : "listen <id>"  "load"  "quit"
#   out: "ready|<phrases>"  "R|<id>|<confidence>|<kind>|<key>"  "N|<id>|<loudest sound 0-100>|<signal problem>"  "error|<why>"
# -Phrases: a text file, one "kind<TAB>key<TAB>spoken form" per line (the songs, artists, albums and genres).
# The microphone is only open between "listen" and its answer.
# -Wav: recognise this sound file instead of the microphone (for tests).
# -ParentId: the game's process; the listener closes when it does.
param([string]$Phrases, [string]$Wav, [int]$ParentId)
$ErrorActionPreference = 'Stop'
# never outlive the game, even if it is ended from Task Manager
if ($ParentId) {
  try {
    Add-Type -TypeDefinition 'public static class HeroSkinsWatch { public static void Start(int pid) { var t = new System.Threading.Thread(() => { try { System.Diagnostics.Process.GetProcessById(pid).WaitForExit(); } catch { } System.Environment.Exit(0); }); t.IsBackground = true; t.Start(); } }'
    [HeroSkinsWatch]::Start($ParentId)
  } catch { }
}
try {
  Add-Type -AssemblyName System.Speech
  $en = [System.Speech.Recognition.SpeechRecognitionEngine]::InstalledRecognizers() | Where-Object { $_.Culture.Name -like 'en*' } | Select-Object -First 1
  if (-not $en) { [Console]::Out.WriteLine('error|no English speech recognition in Windows'); exit 1 }
  $rec = New-Object System.Speech.Recognition.SpeechRecognitionEngine $en
  # how loud the microphone got, so the game can tell "nothing heard" from "the microphone is silent"
  Add-Type -ReferencedAssemblies System.Speech -TypeDefinition 'using System.Speech.Recognition; public static class HeroSkinsEar { public static int Max; public static string Problem = ""; public static void Attach(SpeechRecognitionEngine e) { e.AudioLevelUpdated += (s, a) => { if (a.AudioLevel > Max) Max = a.AudioLevel; }; e.AudioSignalProblemOccurred += (s, a) => { Problem = a.AudioSignalProblem.ToString(); }; } public static void Reset() { Max = 0; Problem = ""; } }'
  [HeroSkinsEar]::Attach($rec)
} catch { [Console]::Out.WriteLine('error|' + $_.Exception.Message); exit 1 }

$sorts = [ordered]@{ 'song' = 'Song'; 'title' = 'Song'; 'name' = 'Song'; 'artist' = 'Artist'; 'band' = 'Artist'; 'album' = 'Album'; 'genre' = 'Genre'; 'year' = 'Year';
  'charter' = 'Charter'; 'playlist' = 'Playlist'; 'length' = 'Song Length'; 'date added' = 'Date Added'; 'newest' = 'Date Added'; 'source' = 'Source'; 'favorites' = 'Favorites' }

function Load-Phrases {
  $c = New-Object System.Speech.Recognition.Choices
  foreach ($k in $sorts.Keys) {
    foreach ($lead in 'sort by', 'sort by the', 'order by') { $c.Add((New-Object System.Speech.Recognition.SemanticResultValue "$lead $k", "sort`t$($sorts[$k])").ToGrammarBuilder()) }
  }
  $n = 0
  if ($Phrases -and (Test-Path -LiteralPath $Phrases)) {
    foreach ($line in [IO.File]::ReadAllLines($Phrases)) {
      $p = $line.Split("`t"); if ($p.Length -lt 3 -or -not $p[2].Trim()) { continue }
      try { $c.Add((New-Object System.Speech.Recognition.SemanticResultValue $p[2], "$($p[0])`t$($p[1])").ToGrammarBuilder()); $n++ } catch { }
    }
  }
  $gb = New-Object System.Speech.Recognition.GrammarBuilder; $gb.Culture = $rec.RecognizerInfo.Culture; $gb.Append($c)
  $rec.UnloadAllGrammars(); $rec.LoadGrammar((New-Object System.Speech.Recognition.Grammar $gb))
  return $n
}

try {
  $count = Load-Phrases
  $rec.InitialSilenceTimeout = [TimeSpan]::FromSeconds(6); $rec.EndSilenceTimeout = [TimeSpan]::FromMilliseconds(400); $rec.BabbleTimeout = [TimeSpan]::FromSeconds(4)
} catch { [Console]::Out.WriteLine('error|' + $_.Exception.Message); exit 1 }
[Console]::Out.WriteLine("ready|$count")

while ($true) {
  $line = [Console]::In.ReadLine()
  if ($null -eq $line -or $line -eq 'quit') { break }
  if ($line -eq 'load') { try { [Console]::Out.WriteLine("ready|$(Load-Phrases)") } catch { [Console]::Out.WriteLine('error|' + $_.Exception.Message) }; continue }
  if ($line -like 'listen *') {
    $id = $line.Substring(7)
    try {
      [HeroSkinsEar]::Reset()
      if ($Wav) { $rec.SetInputToWaveFile($Wav) } else { $rec.SetInputToDefaultAudioDevice() }
      try { $r = $rec.Recognize([TimeSpan]::FromSeconds(8)) } finally { $rec.SetInputToNull() }
      if ($r -and $r.Semantics.Value) { $v = "$($r.Semantics.Value)".Split("`t"); [Console]::Out.WriteLine(('R|{0}|{1:0.00}|{2}|{3}' -f $id, $r.Confidence, $v[0], $v[1])) }
      else { [Console]::Out.WriteLine("N|$id|$([HeroSkinsEar]::Max)|$([HeroSkinsEar]::Problem)") }
    } catch { [Console]::Out.WriteLine("N|$id"); [Console]::Out.WriteLine('error|' + $_.Exception.Message) }
  }
}
