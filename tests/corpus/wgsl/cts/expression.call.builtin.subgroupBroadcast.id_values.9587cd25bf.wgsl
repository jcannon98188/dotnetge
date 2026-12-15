
enable subgroups;

const c = 127;

fn foo() {
  _ = subgroupBroadcast(0, c + 0);
}