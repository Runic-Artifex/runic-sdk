<script lang="ts">
  // Sets the Runic Artifex instance of its subtree, when it is given one, and renders a widget below it.
  import type { RaxInstance } from "@runic-artifex/views";
  import { setRaxInstance } from "../../src/views/index.js";
  import InstanceWidget from "./InstanceWidget.svelte";
  import type { InstanceCounter } from "./instance-counter.js";
  let { instance, source }: { instance: RaxInstance | undefined; source: InstanceCounter } = $props();
  // svelte-ignore state_referenced_locally
  if (instance) setRaxInstance(instance);
</script>

<InstanceWidget {source} />
