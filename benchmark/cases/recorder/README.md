# Keep a triggered camera inside its RAM budget

Design the acquisition planner for a high-speed camera with a slow storage link. Save `plan.py` for standard-library Python 3. It takes one JSON request per line from stdin. Output a JSON list containing one integer exposure-start slot per frame, in input order. Output `null` if no feasible plan exists. Any feasible design passes.

A request has `slots`, `ram`, `drain` (one capacity per slot), and `frames`. Each frame is `[first_start,last_start,exposure_slots,bytes]`. Windows include both endpoints. Frames must start in the listed order. One exposure occupies slots `s` through `s+exposure_slots-1` inclusive. The next exposure may start the following slot. Every frame must finish within the horizon.

At the **end of each slot**, a finishing frame puts all its bytes in RAM. Enforce the RAM cap **before** draining. Then drain up to that slot's capacity, dropping unused bandwidth. The buffer starts empty and must be empty after the final drain. Inputs have at most eight frames and 25 slots. You may search the design space.

Example: `{"slots":4,"ram":4,"drain":[0,4,0,4],"frames":[[0,1,1,4],[1,2,1,4]]}` accepts `[0,2]`. Starting the second frame at slot 1 would overflow RAM before the drain.
