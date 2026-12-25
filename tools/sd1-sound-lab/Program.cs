// SD1 — measure what the game sounds like. Nothing it writes belongs in the repository.
//
//   sd1-sound-lab survey  <match.alrec> <out.csv>             what happens around the pilot, second by second (no window)
//   sd1-sound-lab capture <match.alrec> <out dir> <plan>...   play parts of a recording through the real client and
//                                                             write its sound; needs DISPLAY (Xvfb is enough), no sound card
//       plan = name:start second:seconds:today|new            e.g. heavy:400:15:today
//   sd1-sound-lab analyze <file.wav>...                       loudness, peak and bands, per second and as a whole
//   sd1-sound-lab cues <today.wav> <new.wav>                  how far warnings, hits and a near gun stand out of a battle
//   sd1-sound-lab pair <today.wav> <new.wav> <folder> <name>  the two as 16-bit files for the ear
//   sd1-sound-lab screens <match.alrec> <out dir> Classic|Modern 960x540
//                                                             the volumes page and the recording player, with real keys
//   sd1-sound-lab cs1 <out dir>                               the construction hum, "cloak disengaged" and the lost drones (CS1)
//
// Run from the repository root.
if (args.Length < 2) { Console.WriteLine("see the head of Program.cs"); return 2; }
return args[0] switch
{
    "survey" => Survey.Run(args[1], args[2]),
    "capture" => Capture.Run(args[1], args[2], args[3..]),
    "analyze" => Analyze.Run(args[1..]),
    "pair" => Pair.Run(args[1], args[2], args[3], args[4]),
    "screens" => Screens.Run(args[1], args[2], args[3], args[4]),
    "cs1" => Cs1.Run(args[1]),
    "cues" => Cues.Run(args[1], args[2]),
    _ => 2,
};
