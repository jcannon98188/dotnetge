
enable subgroups;

const const_param : u32 = 0;
override override_param : u32 = 0;

fn foo() {
  let let_param : u32 = 0;
  _ = subgroupShuffleXor(0, let_param);
}