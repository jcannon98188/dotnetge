

fn foo(p : ptr<private, atomic<i32>>) {
  
  atomicExchange(p,1);
}
