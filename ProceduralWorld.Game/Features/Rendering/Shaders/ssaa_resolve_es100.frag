#version 100
precision highp float;

varying vec2 fragTexCoord;

uniform sampler2D texture0;
uniform float invSampleCount;

void main()
{
    vec4 sum = texture2D(texture0, fragTexCoord);
    gl_FragColor = vec4(clamp(sum.rgb * invSampleCount, 0.0, 1.0), 1.0);
}
