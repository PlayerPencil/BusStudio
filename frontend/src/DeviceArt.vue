<script setup lang="ts">
defineProps<{kind:string}>()
</script>
<template>
<svg class="drawing" viewBox="0 0 320 150" aria-hidden="true" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round">
 <g opacity=".2" stroke-width=".8">
  <path v-for="n in 12" :d="'M'+(n*36-162)+' 150l320 -150M'+(n*36-9)+' 150l-320 -150'"/>
 </g>
 <g v-if="kind==='battery'" transform="translate(6 -3)">
  <path fill="currentColor" opacity=".15" stroke="none" d="M41 99l135 49 98-52-126-44z"/>
  <g v-for="n in 5" :transform="'translate('+((5-n)*19)+' '+((n-1)*9)+')'">
   <path fill="var(--skin)" d="M66 36l23-11 89 33-23 11z"/>
   <path fill="var(--face)" d="M66 36l89 33v46L66 82z"/>
   <path fill="var(--side)" d="M155 69l23-11v46l-23 11z"/>
   <path stroke-width="4" d="M86 31l5-2m56 25 6-3"/>
  </g>
  <path d="M114 93l-13 11 11 4-6 13 15-13-11-4z" fill="currentColor"/>
 </g>
 <g v-else-if="kind==='motor'" transform="translate(1 -6)">
  <path fill="var(--side)" d="M77 108l80 32 73-32-81-28z"/>
  <path fill="var(--skin)" d="M79 44Q90 21 116 24l79 28-23 80-78-27Q65 86 79 44Z"/>
  <g v-for="i in 5"><path :d="'M'+(78+Math.abs(i-4)*4)+' '+(27+i*10)+'l70 26'" stroke-width="3"/></g>
  <path d="M123 35V18l32-11 34 13v17l-31 12z" fill="var(--face)"/><path d="M123 18l35 13 31-11m-31 11v18"/>
  <ellipse cx="181" cy="91" rx="38" ry="45" transform="rotate(-22 181 91)" fill="var(--side)"/>
  <ellipse cx="188" cy="91" rx="35" ry="43" transform="rotate(-22 188 91)" fill="var(--face)"/>
  <ellipse cx="190" cy="92" rx="23" ry="29" transform="rotate(-22 190 92)" fill="var(--skin)"/>
  <path d="M186 79q-12 10 4 23l57 20 1-20z" fill="var(--face)"/>
  <ellipse cx="247" cy="112" rx="8" ry="11" transform="rotate(-22 247 112)" fill="var(--side)"/>
 </g>
 <g v-else-if="kind==='temperature'||kind==='climate'">
  <path d="M87 42l86-27 57 24v69l-86 30-57-25z" fill="var(--skin)"/>
  <path d="M87 42l57 24v72l-57-25z" fill="var(--side)"/>
  <path d="M144 66l86-27v69l-86 30z" fill="var(--face)"/>
  <path v-for="n in 7" :d="'M'+(86+n*7)+' '+(49+n*3)+'v41'" stroke-width="2.4"/>
  <path d="M155 76l65-21v34l-65 21z" fill="var(--skin)"/>
  <path d="M161 92l10-3 5-8 6 12 7-23 5 12 6-6 14-5" stroke-width="2.4"/>
  <path v-for="i in 5" :d="'M'+(149+i*13)+' '+(120-i*4.5)+'v1'" stroke-width="5"/>
  <path d="M116 43l59-19m-50 23 59-19m-50 23 59-19"/>
 </g>
 <g v-else>
  <path d="M60 74l100-45 100 45v16l-100 44L60 90z" fill="var(--side)"/>
  <path d="M60 74l100-45 100 45-100 44z" fill="var(--face)"/>
  <path d="M112 63l48-21 48 21v16l-48 21-48-21z" fill="var(--skin)"/>
  <path d="M112 63l48 21 48-21m-48 21v16"/>
  <path v-for="i in 5" :d="'M'+(109+i*9)+' '+(80+i*4)+'l-12 6m57-6 12 6'"/>
 </g>
</svg>
</template>