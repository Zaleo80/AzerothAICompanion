<?php
declare(strict_types=1);

// Read only the public, English monthly goal for Zaleo80. Never forward visitor cookies.
function monthlyProgress(string $html): ?int
{
    $marker = strpos($html, 'sponsors-goal-progress-bar');
    if ($marker === false) return null;
    $start = max(0, $marker - 1600);
    $text = html_entity_decode(strip_tags(substr($html, $start, $marker - $start)), ENT_QUOTES | ENT_HTML5);
    if (!preg_match('/(?<![\d.-])(\d{1,3})%\s+towards\s+\$110\s+per\s+month\s+goal\s*$/iu', $text, $match)) return null;
    return (int)$match[1] <= 100 ? (int)$match[1] : null;
}

function readPublicGoal(): ?int
{
    $request = curl_init('https://github.com/sponsors/Zaleo80');
    if (PHP_OS_FAMILY === 'Windows' && defined('CURLSSLOPT_NATIVE_CA')) {
        curl_setopt($request, CURLOPT_SSL_OPTIONS, CURLSSLOPT_NATIVE_CA);
    }
    curl_setopt_array($request, [
        CURLOPT_RETURNTRANSFER => true,
        CURLOPT_CONNECTTIMEOUT => 3,
        CURLOPT_TIMEOUT => 6,
        CURLOPT_MAXFILESIZE => 3000000,
        CURLOPT_USERAGENT => 'AzerothAICompanion/1.0 (+https://azerothaicompanion.com)',
        CURLOPT_HTTPHEADER => ['Accept: text/html', 'Accept-Language: en-US'],
    ]);
    $html = curl_exec($request);
    return is_string($html) && curl_getinfo($request, CURLINFO_RESPONSE_CODE) === 200
        ? monthlyProgress($html) : null;
}

function cachedGoal(): ?int
{
    $file = fopen(sys_get_temp_dir() . '/aac-zaleo80-goal-v2.json', 'c+');
    if (!$file || !flock($file, LOCK_EX)) return null;
    try {
        $data = json_decode(stream_get_contents($file), true);
        if (($data['expires'] ?? 0) > time()) return $data['percent'] ?? null;
        $percent = readPublicGoal();
        rewind($file);
        ftruncate($file, 0);
        fwrite($file, json_encode(['expires' => time() + ($percent === null ? 300 : 900), 'percent' => $percent]));
        fflush($file);
        return $percent;
    } finally {
        fclose($file);
    }
}

if (PHP_SAPI === 'cli') return;
ini_set('display_errors', '0');
header('Content-Type: application/json; charset=utf-8');
header('Cache-Control: no-store');
try {
    $percent = cachedGoal();
} catch (Throwable $e) {
    $percent = null;
}
echo json_encode(['percent' => $percent]);
