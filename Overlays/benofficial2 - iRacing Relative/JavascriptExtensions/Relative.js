/*
    benofficial2's Official Overlays
    Copyright (C) 2023-2026 benofficial2

    This program is free software: you can redistribute it and/or modify
    it under the terms of the GNU General Public License as published by
    the Free Software Foundation, either version 3 of the License, or
    (at your option) any later version.

    This program is distributed in the hope that it will be useful,
    but WITHOUT ANY WARRANTY; without even the implied warranty of
    MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
    GNU General Public License for more details.

    You should have received a copy of the GNU General Public License
    along with this program.  If not, see <https://www.gnu.org/licenses/>.
*/

function isRelativeOverlayVisible()
{
    const hideInReplay = isnull($prop('benofficial2.Relative.HideInReplay'), true);
    return isGameRunning() && !(hideInReplay && isReplayPlaying());
}

function getRelativeSessionFlag()
{
    if (!isnull($prop('benofficial2.Relative.SessionFlagFrameVisible'), false) || !isRelativeOverlayVisible())
        return '';

    const flags = Number($prop('GameRawData.Telemetry.SessionFlags'));
    const localYellow = 0x00000008 | 0x00000100;
    const fullCourseCaution = 0x00004000 | 0x00008000;

    if (flags & 0x00000010)
        return 'RED FLAG';
    if ((flags & (localYellow | fullCourseCaution)) || Number($prop('DataCorePlugin.GameData.Flag_Yellow')) === 1)
        return 'YELLOW FLAG';
    if ((flags & 0x00000001) || Number($prop('DataCorePlugin.GameData.Flag_Checkered')) === 1)
        return 'CHECKERED FLAG';
    if ((flags & 0x00000002) || Number($prop('DataCorePlugin.GameData.Flag_White')) === 1)
        return 'WHITE FLAG';
    if (flags & 0x00000020)
        return 'BLUE FLAG';
    if ((flags & 0x00000004) || Number($prop('DataCorePlugin.GameData.Flag_Green')) === 1)
        return 'GREEN FLAG';

    return '';
}

function getRelativeSessionFlagColor(flag)
{
    switch (flag)
    {
        case 'RED FLAG': return '#FFFF635F';
        case 'YELLOW FLAG': return '#FFFFCC25';
        case 'CHECKERED FLAG': return '#FFFFFFFF';
        case 'WHITE FLAG': return '#FFFAFAFA';
        case 'BLUE FLAG': return '#FF58A9FA';
        case 'GREEN FLAG': return '#FF52D784';
        default: return '#00000000';
    }
}

function getHighlightedDriverProp(prop)
{
    const carIdx = $prop('benofficial2.Highlighted.CarIdx')
    const prefix = carIdx >= 0 ? 'benofficial2.Highlighted.' : 'benofficial2.Player.'

    if (prop == 'CarClassColor')
        return isnull($prop(prefix + 'StandingsRowAccentColor'), $prop(prefix + prop))

    if (prop == 'CarClassTextColor')
        return isnull($prop(prefix + 'StandingsRowAccentTextColor'), $prop(prefix + prop))

    return $prop(prefix + prop)
}

function getRelativeProp(index, prop)
{
    if (index == 0)
        return getHighlightedDriverProp(prop)
            
    if (index > 0)
        return $prop('benofficial2.Relative.Behind' + format(index - 1, '00') + '.' + prop);
    
    return $prop('benofficial2.Relative.Ahead' + format(Math.abs(index + 1), '00') + '.' + prop);
}

function getStandingsClassProp(classIdx, prop)
{
    return $prop('benofficial2.Standings.Class' + format(classIdx, '00') + '.' + prop);
}

function getRelativeRowVisible(index)
{
    if (index == 0)
        return isnull($prop('benofficial2.Highlighted.CarIdx'), -1) >= 0
        //return isnull(getHighlightedDriverProp('CarIdx'), -1) >= 0
    
    return getRelativeProp(index, 'RowVisible');
}

function getRelativeTextColor(index)
{
    const red = '#FF6345'
    const blue = '#43B7EA'
    const white = 'White'

    const redInPit = '#913927'
    const blueInPit = '#276D8C'
    const whiteInPit = '#828282'

    const highlighted = '#EBAE00'

    if (index == 0)
    {
        const highlight = isnull($prop('benofficial2.Relative.HighlightPlayerRow'), false)
        if (highlight) 
            return white

        return highlighted
    }

    const inPit = getRelativeProp(index, 'InPit');

    if (!isRace()) 
        return inPit ? whiteInPit : white

    const lap = getRelativeProp(index, 'CurrentLapHighPrecision');
    const playerLap = getRelativeProp(0, 'CurrentLapHighPrecision');

    if (playerLap <= 0 || lap <= 0) 
        return inPit ? whiteInPit : white

    let deltaLap = playerLap - lap;

    if (index < 0)
    {
        if (deltaLap < -0.75) 
            return inPit ? redInPit : red

        if (deltaLap > 0.25) 
            return inPit ? blueInPit : blue
    }
    else if (index > 0)
    {
        if (deltaLap < -0.25) 
            return inPit ? redInPit : red

        if (deltaLap > 0.75) 
            return inPit ? blueInPit : blue
    }
    return inPit ? whiteInPit : white
}

function getTireCompoundVisible(index)
{
    if (isnull(getRelativeProp(index, 'TireCompound'), '') == '')
        return false

    // Hide before the race start
    //if (isRace()) 
    //    return isRaceStarted()

    return true
}

function getClassSof(classIdx)
{
    return isnull(getStandingsClassProp(classIdx, 'Sof'), 0);
}

function truncateToDecimal(num, decimals) 
{
  const factor = Math.pow(10, decimals)
  return (Math.floor(num * factor) / factor).toFixed(decimals)
}

function formatSafetyRating(license, sr)
{
    let rating = String(license) + ' '

    if (Number(sr) <= 0.01)
        return rating + '--'
    
    return rating + truncateToDecimal(Number(sr), 1)
}

function formatIRating(iRating)
{
    if (Number(iRating) / 1000 <= 0.01)
        return '--'
    
    return truncateToDecimal(Number(iRating) / 1000, 1) + 'k';
}
