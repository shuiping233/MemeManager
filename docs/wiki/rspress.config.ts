import * as path from 'node:path';
import { defineConfig } from 'rspress/config';

export default defineConfig({
  root: path.join(__dirname, 'docs'),
  outDir: path.join(__dirname, 'dist'),
  icon: '/icon.png',
  globalStyles: path.join(__dirname, 'styles/index.css'),
  title: 'MemeManager',
  description: '基于 .NET 10 与 WinUI 3 的高效本地表情包管理工具',
  lang: 'zh',
  locales: [
    {
      lang: 'zh',
      label: '简体中文',
      title: 'MemeManager',
      description: '基于 .NET 10 与 WinUI 3 的高效本地表情包管理工具',
    },
    {
      lang: 'en',
      label: 'English',
      title: 'MemeManager',
      description: 'An efficient local meme manager built with .NET 10 and WinUI 3',
    },
  ],
  themeConfig: {
    lastUpdated: true,
    socialLinks: [
      {
        icon: 'github',
        mode: 'link',
        content: 'https://github.com/shuiping233/MemeManager',
      },
    ],
    locales: [
      {
        lang: 'zh',
        label: '简体中文',
        outlineTitle: '本页目录',
        prevPageText: '上一页',
        nextPageText: '下一页',
        searchPlaceholderText: '搜索文档',
        nav: [
          {
            text: '使用指南',
            link: '/guide/getting-started',
            activeMatch: '/guide/',
          },
          {
            text: 'GitHub Releases',
            link: 'https://github.com/shuiping233/MemeManager/releases/latest',
          },
          {
            text: 'CNB Releases',
            link: 'https://cnb.cool/shuiping233/MemeManager/-/releases',
          },
        ],
        sidebar: {
          '/guide/': [
            {
              text: '开始使用',
              items: [
                {
                  text: '快速上手',
                  link: '/guide/getting-started',
                },
              ],
            },
          ],
        },
      },
      {
        lang: 'en',
        label: 'English',
        outlineTitle: 'On this page',
        prevPageText: 'Previous',
        nextPageText: 'Next',
        searchPlaceholderText: 'Search docs',
        nav: [
          {
            text: 'Guide',
            link: '/en/guide/getting-started',
            activeMatch: '/en/guide/',
          },
          {
            text: 'GitHub Releases',
            link: 'https://github.com/shuiping233/MemeManager/releases/latest',
          },
          {
            text: 'CNB Releases',
            link: 'https://cnb.cool/shuiping233/MemeManager/-/releases',
          },
        ],
        sidebar: {
          '/en/guide/': [
            {
              text: 'Getting Started',
              items: [
                {
                  text: 'Quick Start',
                  link: '/en/guide/getting-started',
                },
              ],
            },
          ],
        },
      },
    ],
  },
});
