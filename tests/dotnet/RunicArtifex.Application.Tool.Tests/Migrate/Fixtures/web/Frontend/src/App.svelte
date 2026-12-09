<script lang="ts">
  import { RunicHostedRegion, useRunicInstance } from "@runic-artifex/svelte";
  const instance = useRunicInstance();
</script>

<RunicHostedRegion {instance} />
