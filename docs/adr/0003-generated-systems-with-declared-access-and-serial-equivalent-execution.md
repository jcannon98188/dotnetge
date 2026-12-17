# Systems are generated, declare their access, and execute as if serial

A System is an attributed method whose parameters (Queries, Services, Resources, Events) are injected by source-generated code, and the generator derives the System's read and write access from those parameters. The scheduler orders Systems within a Phase by explicit before/after constraints and System Sets, breaking ties by registration order, and uses declared access to run non-conflicting Systems in parallel on desktop. Both the parallel executor and the single-threaded executor (the only one on browser WASM, where Mono threads are experimental) must produce the same results as that deterministic serial order. Structural changes made in a System go through Command Buffers applied at scheduler-inserted sync points. We chose this over letting parallelism change results because replication, replays, tests and debugging all need the same input to give the same output, and over hand-registered Systems because registration lists and access annotations drift from the code. Authors cannot rely on the order of unconstrained Systems beyond registration order, and a System's parameter list is part of its scheduling contract.

## Considered Options

- **Hand-registered Systems with manually stated dependencies**: no generator needed, but access declarations drift from what the System actually touches.
- **Infer access by analysing System bodies**: fragile and slow, and defeated by calls into other code.
- **Relaxed ordering between unconstrained conflicting Systems (an error or undefined order)**: safer for parallelism, but tedious for authors and non-deterministic.
- **Immediate structural changes during iteration**: simpler to write, but invalidates iteration and cannot be made parallel-safe.

## Consequences

- Amended by ADR 0034: a System's parameter list also declares Service, Resource and Event access (`in` shares, `ref` is exclusive; Events by sender and reader), and the scheduler orders by it as it does for Components; serial equivalence is unchanged.
