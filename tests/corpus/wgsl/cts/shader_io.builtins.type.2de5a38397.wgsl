struct MyStruct {
  value : u32
};

enable subgroups;
@compute @workgroup_size(1)
    fn main(@builtin(subgroup_size) value : MyStruct)  {
      
    }
  