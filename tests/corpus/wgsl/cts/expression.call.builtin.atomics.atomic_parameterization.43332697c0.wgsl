

fn foo(p : ptr<private, atomic<u32>>) {
  
  atomicSub(p,1);
}
