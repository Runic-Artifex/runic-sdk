<script lang="ts">
  import { RaxHostedRegion, useRaxInstance } from "@runic-artifex/svelte";
  const instance = useRaxInstance();
</script>

<RaxHostedRegion {instance} />
