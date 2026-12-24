import { expect, test } from '@playwright/test'
import { spawn, spawnSync } from 'node:child_process'
import { mkdtempSync, readdirSync, rmSync, writeFileSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { serializeNativeWidgetCommand } from '../../src/shared/native-widget-protocol'

const interactionHarness = String.raw`
using System;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace LightTodo.Widget
{
    public static class InteractionRegressionTests
    {
        [STAThread]
        public static int Main()
        {
            var failures = 0;
            failures += RunTest(VerifyInputSources);
            failures += RunTest(VerifyMovedEvents);
            failures += RunTest(VerifyFlowVisibility);
            return failures;
        }

        private static int RunTest(Action test)
        {
            try
            {
                test();
                return 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
                return 1;
            }
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        private static void VerifyInputSources()
        {
            var run = new Run("普通文字");
            var text = new TextBlock();
            text.Inlines.Add(run);
            Require(WidgetInput.CanStartWindowDrag(run), "Run 应允许拖动且不能抛异常");
            Require(WidgetInput.CanStartWindowDrag(new DependencyObject()), "普通 DependencyObject 应允许拖动且不能抛异常");
            var button = new Button { Content = text };
            Require(!WidgetInput.CanStartWindowDrag(run), "按钮内的 Run 应拒绝拖动");
            Require(!WidgetInput.CanStartWindowDrag(new TextBox()), "TextBox 应拒绝拖动");
            Require(!WidgetInput.CanStartWindowDrag(new ScrollBar()), "ScrollBar 应拒绝拖动");
            Require(!WidgetInput.CanStartWindowDrag(new SortGrip()), "SortGrip 应拒绝拖动");
            Require(!WidgetInput.CanStartWindowDrag(new ResizeGrip()), "ResizeGrip 应拒绝拖动");
        }

        private static void VerifyMovedEvents()
        {
            new Application();
            var widget = new WidgetWindow();
            var report = typeof(WidgetWindow).GetMethod("ReportWindowMove", BindingFlags.Instance | BindingFlags.NonPublic);
            Require(report != null, "缺少拖动完成后的坐标报告逻辑");
            widget.Left = 80;
            widget.Top = 60;
            report.Invoke(widget, new object[] { 80, 60 });
            widget.Left = 200;
            widget.Top = 150;
            report.Invoke(widget, new object[] { 80, 60 });
        }

        private static AnimationClock GetFlowClock(LiquidGlassLayer liquid)
        {
            var field = typeof(LiquidGlassLayer).GetField("flowClock", BindingFlags.Instance | BindingFlags.NonPublic);
            Require(field != null, "流光层应持有可暂停的动画时钟");
            return (AnimationClock)field.GetValue(liquid);
        }

        private static void VerifyFlowVisibility()
        {
            var host = new Window
            {
                Width = 20,
                Height = 20,
                Left = -10000,
                Top = -10000,
                WindowStyle = WindowStyle.None,
                ShowActivated = false,
                ShowInTaskbar = false,
            };
            var liquid = LiquidGlassLayer.Create();
            host.Content = liquid;
            liquid.SetAnimationsEnabled(false);
            host.Show();
            Require(GetFlowClock(liquid) == null,
                "MotionEnabled 关闭时显示贴片也不能启动环境流光");
            host.Hide();
            liquid.SetAnimationsEnabled(true);
            Require(GetFlowClock(liquid) == null,
                "隐藏贴片不能启动环境流光");
            host.Show();
            var clock = GetFlowClock(liquid);
            Require(clock != null && !clock.IsPaused, "显示贴片应恢复环境流光");
            host.Hide();
            liquid.Dispatcher.Invoke(delegate { }, DispatcherPriority.Render);
            Require(clock != null && clock.IsPaused, "隐藏贴片应暂停环境流光，IsVisible=" + liquid.IsVisible + "，IsPaused=" + clock.IsPaused);
            host.Show();
            liquid.Dispatcher.Invoke(delegate { }, DispatcherPriority.Render);
            Require(!clock.IsPaused, "重新显示贴片应恢复同一个环境流光时钟");
            liquid.SetAnimationsEnabled(false);
            Require(liquid.FlowTransform.X == 0, "关闭动画应重置流光位置");
            host.Close();
        }
    }
}
`

test('native interaction helpers preserve input, visibility, and move semantics', () => {
  const directory = mkdtempSync(join(tmpdir(), 'native-widget-interaction-'))
  try {
    const harness = join(directory, 'InteractionRegressionTests.cs')
    const executable = join(directory, 'InteractionRegressionTests.exe')
    writeFileSync(harness, interactionHarness)
    const framework = join(process.env.WINDIR ?? 'C:/Windows', 'Microsoft.NET/Framework64/v4.0.30319')
    const gac = join(process.env.WINDIR ?? 'C:/Windows', 'Microsoft.Net/assembly')
    const references = [
      'mscorlib.dll',
      'System.dll',
      'System.Core.dll',
      'System.Drawing.dll',
      'System.Runtime.Serialization.dll',
      'System.Web.Extensions.dll',
      'System.Xaml.dll',
      'WindowsBase.dll',
      'PresentationCore.dll',
      'PresentationFramework.dll',
    ]
    const wpfReferences: Record<string, string> = {
      'WindowsBase.dll': join(gac, 'GAC_MSIL/WindowsBase/v4.0_4.0.0.0__31bf3856ad364e35/WindowsBase.dll'),
      'PresentationCore.dll': join(gac, 'GAC_64/PresentationCore/v4.0_4.0.0.0__31bf3856ad364e35/PresentationCore.dll'),
      'PresentationFramework.dll': join(gac, 'GAC_MSIL/PresentationFramework/v4.0_4.0.0.0__31bf3856ad364e35/PresentationFramework.dll'),
    }
    const sources = readdirSync('native-widget')
      .filter(file => file.endsWith('.cs') && file !== 'Program.cs')
      .map(file => join(process.cwd(), 'native-widget', file))
    const compilation = spawnSync(join(framework, 'csc.exe'), [
      '/nologo',
      '/unsafe',
      '/target:exe',
      '/platform:x64',
      `/out:${executable}`,
      ...references.map(reference => `/reference:${wpfReferences[reference] ?? join(framework, reference)}`),
      harness,
      ...sources,
    ], { encoding: 'utf8' })
    expect(compilation.status, compilation.stderr || compilation.stdout).toBe(0)
    const result = spawnSync(executable, [], { encoding: 'utf8' })
    expect(result.status, result.stderr || result.stdout).toBe(0)
    const events = result.stdout.trim().split(/\r?\n/).filter(Boolean).map(line => JSON.parse(line))
    expect(events).toEqual([{ type: 'moved', x: 200, y: 150 }])
  } finally {
    rmSync(directory, { recursive: true, force: true })
  }
})

test('native layered widget accepts Unicode state and recovers from an invalid command', async () => {
  const child = spawn(join(process.cwd(), 'native-widget/bin/LightTodo.Widget.exe'), [], {
    stdio: ['pipe', 'pipe', 'pipe'],
    windowsHide: true,
  })
  const events: Array<{ type: string; message?: string }> = []
  let buffer = ''
  child.stdout.on('data', chunk => {
    buffer += chunk.toString()
    const lines = buffer.split(/\r?\n/)
    buffer = lines.pop() ?? ''
    for (const line of lines) if (line) events.push(JSON.parse(line))
  })
  try {
    await expect.poll(() => events.some(event => event.type === 'ready')).toBe(true)
    const tasks = Array.from({ length: 9 }, (_, index) => ({
      id: `task-${index}`,
      listId: 'list-1',
      title: index === 0 ? '原生中文任务' : `任务 ${index}`,
      dueLocal: null,
      completedAt: null,
    }))
    child.stdin.write(serializeNativeWidgetCommand({
      type: 'init',
      snapshot: {
        lists: [{ id: 'list-1', name: '我的待办', createdAt: '', updatedAt: '' }],
        selectedListId: 'list-1',
        tasks,
        position: { displayId: 4239051520, x: 80, y: 80, width: 360, height: 472 },
      },
    }) + '\n')
    child.stdin.write('{"type":"invalid-command"}\n')
    await expect.poll(() => events.some(event => event.type === 'error')).toBe(true)
    const exited = new Promise<number | null>(resolve => child.once('exit', resolve))
    child.stdin.write(serializeNativeWidgetCommand({ type: 'shutdown' }) + '\n')
    expect(await exited).toBe(0)
    expect(events.filter(event => event.type === 'error')).toHaveLength(1)
  } finally {
    if (child.exitCode === null) child.kill()
  }
})
