# A finished avatar that costs less to draw

**Product direction, 2026-12-30.** Design for creators who already use d4rkAvatarOptimizer, AAO or both. Keep their tools, settings and workflow. These priorities guide the product. They are not survey results.

**Shipping behavior.** The [AMUSE Avatar Optimizer instructions](../../README.md) describe the 0.3.0 path, including alpha separation, merging and experimental atlasing. The experiment below is separate. It must not migrate those settings or run alongside that component on one root.

## Add a component and build

The default goal is Performance. Choose clear wins automatically, including after updates. Leave uncertain tradeoffs alone. Require neither a preview nor a choice of algorithms. Prioritize what other viewers see at social distances. Guard against large slowdowns in mirrors and close views. Keep detail in photos and face-to-face. Differences visible only through magnification or image subtraction are acceptable. A broken gimmick is not.

Preserve the hierarchy, parents, bones and coordinate spaces. Test locomotion through its transform chain, not just a still pose. Test outfit changes, sliders, swaps and independent visibility through complete control cycles. If custom animation or shaders are blocked, simpler shading is acceptable. New exposure, missing parts and stuck-on parts are not.

Protect a selected part and the resources and controls it depends on, even across branches. Unknown dependencies protect the affected work, not unrelated geometry. Explain the link, the lost opportunity and the next useful action. Never override another optimizer. Recommend a setting only when a comparison isolates its effect.

Keep Play Mode fast with a one-session comparison against AMUSE off. Offer a full-quality rehearsal. Longer upload searches may improve rendering and texture choices, not silently change how controls work. Let the creator compare recent local results. Distinguish processing success from verified appearance and behavior.

## First experiment: a full-quality slot ceiling

On a separate experimental root, save a positive upper bound on the final PC SDK **Material Slots** statistic. It counts neither distinct materials nor just active draws. Label scene inventory as an estimate. **Find layouts** should warn about generated files and caches, then run cancellable local comparisons on fresh temporary copies. Never run comparison builds implicitly on upload. Mark results stale when inputs change.

Compare the unchanged stack with actual full-quality alternatives. Prefer doing nothing on a tie. Avoid predictable rank regressions. If no measured option meets the ceiling, show the closest valid result found and what blocked the next saving. A bounded search cannot prove impossibility. Let the creator accept that measured miss once for this avatar and input without changing the saved goal. Missing evidence is not a hit.

Start with adjacent equal surfaces and a patterned fabric whose differing texture tiling might move into mesh coordinates. Keep the same image, rig and working accessory toggle. Test the fallback and every coordinate reader. Reject extra geometry, passes, shader samples or retained texture bytes for this automatic change. Do not offer simplification or higher-cost choices in this experiment.

## What would earn a wider release?

1. On both supported PC Editors, beat the better final result of the same stack without AMUSE and with 0.3.0 on a redistributable example. Exercise AAO and d4rk with Modular Avatar separately. Give no credit for an upstream or downstream saving. If both stacks already solve the example and its offset and toggled variants, stop and investigate a real blocker.
2. Compare visible features and silhouettes from near, ordinary, oblique and distant views under different lighting. Include a deliberately wrong control. Check movement and visibility over time. Count SDK slots, assigned materials, active draws, passes, memory and preprocessing separately. Compare repeated synchronized renders against control variation. A noisy tie is not a speedup.
3. Before widening coverage, require an incremental final slot or measured render win on an unchanged independently authored avatar with its usual stack. Reject new appearance, control, movement or rank regressions. Use reviewed aggregates only. If the win disappears, investigate the closest blocked use rather than adding machinery.

## Later choices, not promises

Suppose the goal is eight and the best ordinary result found uses eleven. Offer eleven at full fidelity, eight with a disclosed visual simplification, or eight with the original look at higher cost **only when those outcomes exist**. Resolve new tradeoffs before upload. Remember each approved kind of compromise on the avatar. Reduced textile detail can carry over to similar new clothing, not to removing a static glow. Show a new example for a different compromise. Never trade away a working control. Hide predicted slowdowns behind an explicit advanced choice and label the cost.

Treat Poiyomi and lilToon as input languages. A shared draw could preserve different lighting and effects. Equal property names do not establish equal equations. A parser, common representation, generated shader or wholesale rewrite must beat simpler alternatives under the same evidence, downstream measurement and creator-choice tests. No technique earns a separate default pass by existing.
