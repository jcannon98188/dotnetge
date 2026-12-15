fn f(x: f32, v: vec3f) -> f32 {
  let a = abs(x) + sin(x) + cos(x) + tan(x) + sqrt(abs(x)) + floor(x) + ceil(x) + round(x) + fract(x) + trunc(x);
  let b = min(x, 1.0) + max(x, 0.0) + clamp(x, 0.0, 1.0) + mix(0.0, 1.0, x) + smoothstep(0.0, 1.0, x) + step(0.5, x);
  let c = pow(abs(x), 2.0) + exp(x) + log(abs(x)) + exp2(x) + log2(abs(x)) + inverseSqrt(abs(x)) + sign(x);
  let d = length(v) + distance(v, v) + dot(v, v);
  let e = faceForward(v, v, v) + reflect(v, v) + refract(v, v, 0.5);
  return a + b + c + d + e.x;
}
