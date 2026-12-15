
      enable f16;

      @compute @workgroup_size(1)
      fn main() {
        var test: f16 = 0xEp-2h;
      }