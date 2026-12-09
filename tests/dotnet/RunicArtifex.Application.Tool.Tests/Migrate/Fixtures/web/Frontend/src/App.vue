<script setup lang="ts">
import { RunicViewOutlet } from "@runic-artifex/vue";
</script>

<template>
  <RunicViewOutlet name="main" @runicregionstatechange="() => {}" />
</template>
