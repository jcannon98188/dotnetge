override o : i32 = 1;
    struct valid_S {
      x : u32
    }
    struct invalid_S {
      x : array<u32>
    }
    const x : array<i32, 4> = array<i32, 4>(1,2,3,4);