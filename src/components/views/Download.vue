<script setup lang="ts">
import { onBeforeUnmount, reactive } from 'vue'
import { createReleaseClient } from '../../releaseData'
import type { StableVersions } from '../../downloadSources'
import GithubRelease from "../controls/GithubRelease.vue";
import CodeBlock from "../controls/CodeBlock.vue";
import { t } from "../../i18n";

const client = createReleaseClient(reactive<StableVersions>({}))
onBeforeUnmount(client.dispose)
</script>

<template>
  <div>
    <div class="header">
      <h1>{{ t('download.title') }}</h1>
    </div>
    <p>{{ t('download.speedTip') }}</p>

    <div class="header">
      <h1>{{ t('download.stableTitle') }}</h1>
      <p>{{ t('download.stableDesc') }}</p>
    </div>
    <h2>{{ t('download.packages') }}</h2>
    <GithubRelease :client="client" />

    <h2>{{ t('download.aurSource') }}</h2>
    <CodeBlock code="paru -S bedrockboot" />

    <div class="header">
      <h1>{{ t('download.previewTitle') }}</h1>
      <p>{{ t('download.previewDesc') }}</p>
    </div>
    <h2>{{ t('download.packages') }}</h2>
    <GithubRelease :client="client" prerelease />
  </div>
</template>

<style scoped>

h2 {
  margin-top: 32px;
  margin-bottom: 12px;
  font-size: 20px;
  font-weight: 600;
}
</style>
