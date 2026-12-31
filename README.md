# Orbit Valley

**[Play Orbit Valley in your browser](https://lucy-giang3.github.io/Orbit-Valley/)** · Desktop keyboard and mouse · ~75 MB first load · Unity 6 · C# · URP

One night, three judges, and a perfect 30 to chase. Check in with Rupert at Baby Bear Lodge, pick a line through the floodlit slopes, and land tricks before you cross the finish. The judges reveal their marks one at a time.

![A run through Orbit Valley, from takeoff to landing](media/run.gif)

I started with plans for a much larger ski resort. For this solo demo, I narrowed the game down to a single competition so I could spend more time on the feel of a turn, the timing of a landing, and the transition from a quiet lodge to a live broadcast.

## First run

Select **Start Game** with **Enter**. Walk up to Rupert and press **E** to register. In the air, try a short grab first. Release **E** before touchdown, even if the board looks level.

| Action | Controls |
| --- | --- |
| Navigate menus | WASD or arrows, Enter to select |
| Walk / sprint in the lodge | WASD / hold Shift |
| Talk or advance / previous instruction | E / Q |
| Push off / carve / brake | W / A or D / Shift |
| Jump / grab | Space / hold E in the air |
| Spin / flip | A or D / W or S while grabbing |
| Look around / look back | Mouse / Tab |
| Toggle the guide / pause | P / Esc |

## Getting the board to feel right

The first version lost so much speed on uneven snow that a small bump could stop the rider. Lowering friction helped, but the board still needed to bite into a turn. In [SnowboardController](Assets/Scripts/Player/SnowboardController.cs) I project the board's heading onto the slope, separate forward and sideways motion, and increase lateral grip as the player carves. A downhill boost helps the board carry speed over bumps. It switches off on ramps so the launch follows the approach.

I kept the rider's collision shape stable and rotate the visible model during tricks. That avoids unpredictable collisions halfway through a flip, but it means the game has to judge the landing explicitly. I compare the rider's up vector with the snow normal and check the rotation against the nearest half-turn. That lets the rider land facing either way. Touching down sideways, upside down, or still grabbing causes a wipeout.

Spins and flips share a limited turning force. Reversing direction takes time, and control drops on descent. Releasing the grab slows rotation gradually. The player has to decide when to stop a trick while there is still time to land it.

| Carving | Braking |
| --- | --- |
| ![One narrow curved groove following the tail](media/carve.png) | ![The board pushes a wider strip of snow under braking](media/brake.png) |

[The track mesh](Assets/Scripts/Player/SnowboardTrackEffect.cs) originally widened whenever the board turned across its direction of travel. That made a carve look like a skid. I moved the normal contact point to the animated tail marker and blend toward a full-width sweep only under braking.

## Building a place around the race

![The lodge counter, board rack and Rupert](media/lodge.png)

I wanted players to see where they were headed before leaving the lodge. The window looks out onto rolling snow and the same pine models used on the course. Inside, warm lights, a check-in sign and the board rack draw the eye toward Rupert. Outside, alternating floodlights mark the trail edges, red accents pick out ramps, and a glowing checkered boundary signals the finish.

![The course under floodlights during the opening broadcast](media/course.png)

[Course audio](Assets/Scripts/CourseAudio.cs) uses separate wind, riding and braking loops. A landing gets a short impact sound. A drumroll and three card cues give the judges' reveal its own rhythm. The broadcast cameras, dialogue, instructions, race and results are phases of [one run controller](Assets/Scripts/DemoRun.cs), so the game can hand control to the player after the countdown and take it back for the finish.

## Where I spent the frame budget

| Problem | Implementation and tradeoff |
| --- | --- |
| Trees disappeared during camera cuts | The [terrain generator](Assets/Scripts/Environment/ProceduralSlopeGenerator.cs) culls against the active broadcast or gameplay camera. It refreshes immediately on cuts and reuses pooled trees between views. This shifts some work to camera changes. |
| Thousands of terrain samples need local bump heights | A spatial grid narrows each lookup to nearby bump candidates. Building the grid costs memory and setup time, but avoids scanning every bump for every sample. |
| A long course needs many floodlights | [NightCourse](Assets/Scripts/Environment/NightCourse.cs) checks distances every 0.2 seconds and enables lights within 115 metres of the rider. Distant fixtures stay visible without lighting the entire valley at once. |
| Procedural windows leaked onto roofs and foundations | An [editor bake](Assets/Editor/VillageBaker.cs) separates wall, roof, trim, foundation, window and door surfaces. The [village shader](Assets/Shaders/Village.shader) uses world-scale materials and per-window variation. Geometry edits require a rebake. |

## Feedback and replay

The instructions teach one idea at a time. During a run, the compact guide can be hidden independently of trick names and the wrong-way warning. I use horizontal travel direction for that warning so a rider climbing a ramp still reads as moving down the course. Landing outside the trails fades the rider back to the center route.

![Judges revealing their scores](media/judges.gif)

Three routes give players different approaches to the ramps. A short combo window rewards linking tricks, while the [judging logic](Assets/Scripts/DemoRun.cs) weighs difficulty, successful landings and precision. Wipeouts deduct points after the score cap, so extra tricks cannot simply erase a crash. Small variations give the judges different opinions, but an earned perfect 30 is protected. **Play again** skips the lodge for a quick retry.

## Modeling and animation

I modeled and animated all the 3D characters, props and environments. The deer, beaver and rabbit share a rig and score-raising animation. Species-specific features and staggered breathing distinguish them. [JudgesDesk](Assets/Scripts/JudgesDesk.cs) tracks the hand bones so each sign follows the animation once it leaves the table.

## Repository scope

This portfolio contains the C# gameplay systems, editor tools, shaders and captured media. The full Unity project, source models, textures and audio are kept separately. The two GIFs show separate Unity Play Mode captures of a 180 grab and the judges’ reveal. The [browser build](https://lucy-giang3.github.io/Orbit-Valley/) is the playable version. Built with Unity 6000.6.11f1, Universal Render Pipeline, Cinemachine and the Input System.
