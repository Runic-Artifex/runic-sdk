<script lang="ts">
  import { RaxHostedRegion } from "../../src/experimental.js";
  let { states }: { states: string[] } = $props();
</script>

<RaxHostedRegion name="check" sizing="content-height" label="System check" class="step" onstatechange={state => states.push(state)}>
  {#snippet fallback(state)}<p>fallback {state}</p>{/snippet}
</RaxHostedRegion>
